using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using OnlineShop.Common.Repositories;
using OnlineShop.Common.Services;
using OnlineShop.Infrastructure;
using OnlineShop.Infrastructure.Identity;
using OnlineShop.Infrastructure.Models;
using OnlineShop.Infrastructure.Repositories;
using OnlineShop.REST.Models;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.CustomSchemaIds(type => type.FullName);
});
builder.Services.AddAuthorization();
builder.Services.AddProblemDetails();
builder.Services.AddDbContext<OnlineShopContext>();
builder.Services.AddScoped(typeof(IRepository<>), typeof(EntityFrameworkRepository<>));

// Keep using the asynchronous generic CRUD service from Lab 3/4.
builder.Services.AddScoped<ICrudServiceAsync<ProductModel>>(services =>
    new CrudServiceAsync<ProductModel>(services.GetRequiredService<IRepository<ProductModel>>()));
builder.Services.AddScoped<ICrudServiceAsync<CustomerModel>>(services =>
    new CrudServiceAsync<CustomerModel>(services.GetRequiredService<IRepository<CustomerModel>>()));

// ASP.NET Core Identity provides /login, /refresh and the other built-in endpoints.
// Its access tokens are Bearer tokens (opaque tokens, not JWTs).
builder.Services
    .AddIdentityApiEndpoints<OnlineShopUser>(options =>
    {
        OnlineShopIdentityOptions.ConfigureStoreSchema(options);
        options.User.RequireUniqueEmail = true;
        options.Password.RequiredLength = 8;
        options.Password.RequireDigit = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireUppercase = true;
        options.Password.RequireNonAlphanumeric = true;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(10);
    })
    .AddRoles<IdentityRole>()
    .AddEntityFrameworkStores<OnlineShopContext>();

var app = builder.Build();

// Apply Lab 3 and Lab 5 migrations, then ensure the three application roles exist.
using (var scope = app.Services.CreateScope())
{
    var services = scope.ServiceProvider;
    var db = services.GetRequiredService<OnlineShopContext>();
    await db.Database.MigrateAsync();

    var roleManager = services.GetRequiredService<RoleManager<IdentityRole>>();
    foreach (string roleName in AppRoles.All)
    {
        if (!await roleManager.RoleExistsAsync(roleName))
        {
            var roleResult = await roleManager.CreateAsync(new IdentityRole(roleName));
            if (!roleResult.Succeeded)
            {
                throw new InvalidOperationException(
                    $"Could not create role '{roleName}': {string.Join("; ", roleResult.Errors.Select(e => e.Description))}");
            }
        }
    }

    // Create or promote the initial administrator only when credentials are provided
    // through environment variables/app settings. No default password is shipped.
    var adminEmail = builder.Configuration["Identity:AdminEmail"] ?? builder.Configuration["IDENTITY_ADMIN_EMAIL"];
    var adminPassword = builder.Configuration["Identity:AdminPassword"] ?? builder.Configuration["IDENTITY_ADMIN_PASSWORD"];
    if (!string.IsNullOrWhiteSpace(adminEmail) && !string.IsNullOrWhiteSpace(adminPassword))
    {
        var userManager = services.GetRequiredService<UserManager<OnlineShopUser>>();
        var admin = await userManager.FindByEmailAsync(adminEmail);
        if (admin is null)
        {
            admin = new OnlineShopUser
            {
                UserName = adminEmail,
                Email = adminEmail,
                EmailConfirmed = true,
                DisplayName = "OnlineShop Administrator"
            };

            var createResult = await userManager.CreateAsync(admin, adminPassword);
            if (!createResult.Succeeded)
            {
                throw new InvalidOperationException(
                    "Could not create the initial administrator: " +
                    string.Join("; ", createResult.Errors.Select(e => e.Description)));
            }
        }

        if (!await userManager.IsInRoleAsync(admin, AppRoles.Administrator))
        {
            var roleResult = await userManager.AddToRoleAsync(admin, AppRoles.Administrator);
            if (!roleResult.Succeeded)
            {
                throw new InvalidOperationException(
                    "Could not assign the Administrator role: " +
                    string.Join("; ", roleResult.Errors.Select(e => e.Description)));
            }
        }
    }
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler();
    app.UseHsts();
}

app.UseSwagger();
app.UseSwaggerUI();
app.UseAuthentication();
app.UseAuthorization();

// Built-in Identity endpoints: /api/identity/login, /api/identity/refresh, etc.
app.MapGroup("/api/identity").MapIdentityApi<OnlineShopUser>();

// Custom registration assigns every self-registered account the least-privileged Customer role.
app.MapPost("/api/auth/register", async (
    RegisterRequest request,
    UserManager<OnlineShopUser> userManager) =>
{
    var validationResults = new List<ValidationResult>();
    if (!Validator.TryValidateObject(request, new ValidationContext(request), validationResults, validateAllProperties: true))
    {
        var validationErrors = validationResults
            .SelectMany(result => result.MemberNames.Select(member => new { Member = member, Error = result.ErrorMessage ?? "Invalid value." }))
            .GroupBy(item => item.Member)
            .ToDictionary(group => group.Key, group => group.Select(item => item.Error).ToArray());
        return Results.ValidationProblem(validationErrors);
    }

    var email = request.Email.Trim();
    var user = new OnlineShopUser
    {
        UserName = email,
        Email = email,
        DisplayName = string.IsNullOrWhiteSpace(request.DisplayName) ? null : request.DisplayName.Trim()
    };

    var createResult = await userManager.CreateAsync(user, request.Password);
    if (!createResult.Succeeded)
    {
        var errors = createResult.Errors
            .GroupBy(error => error.Code)
            .ToDictionary(group => group.Key, group => group.Select(error => error.Description).ToArray());
        return Results.ValidationProblem(errors);
    }

    var roleResult = await userManager.AddToRoleAsync(user, AppRoles.Customer);
    if (!roleResult.Succeeded)
    {
        await userManager.DeleteAsync(user);
        return Results.Problem(
            title: "Registration failed",
            detail: string.Join("; ", roleResult.Errors.Select(error => error.Description)),
            statusCode: StatusCodes.Status500InternalServerError);
    }

    return Results.Created($"/api/auth/users/{user.Id}", new
    {
        user.Id,
        user.Email,
        user.DisplayName,
        Role = AppRoles.Customer
    });
})
.AllowAnonymous()
.WithName("RegisterOnlineShopUser")
.WithTags("Authentication");

app.MapGet("/api/auth/me", async (HttpContext httpContext, UserManager<OnlineShopUser> userManager) =>
{
    var user = await userManager.GetUserAsync(httpContext.User);
    if (user is null)
        return Results.Unauthorized();

    return Results.Ok(new
    {
        user.Id,
        user.Email,
        user.DisplayName,
        Roles = await userManager.GetRolesAsync(user)
    });
})
.RequireAuthorization()
.WithTags("Authentication");

app.MapControllers();
app.MapGet("/health", () => Results.Ok(new { status = "healthy" }));
app.MapGet("/", () => Results.Redirect("/swagger"));

app.Run();

public partial class Program { }
