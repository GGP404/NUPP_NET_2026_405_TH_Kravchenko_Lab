using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using OnlineShop.Infrastructure.Identity;
using OnlineShop.REST.Models;

namespace OnlineShop.REST.Controllers;

[ApiController]
[Route("api/admin/users")]
[Authorize(Roles = AppRoles.Administrator)]
[Produces("application/json")]
public sealed class AdminUsersController : ControllerBase
{
    private readonly UserManager<OnlineShopUser> _userManager;

    public AdminUsersController(UserManager<OnlineShopUser> userManager)
    {
        _userManager = userManager;
    }

    /// <summary>Assigns one of the predefined application roles to a user.</summary>
    [HttpPost("{userId}/roles")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> AddRole(string userId, RoleAssignmentModel model)
    {
        var user = await _userManager.FindByIdAsync(userId);
        if (user is null)
            return NotFound(new { message = "User was not found." });

        string role = model.Role.Trim();
        if (!AppRoles.All.Contains(role, StringComparer.OrdinalIgnoreCase))
            return BadRequest(new { message = "Role must be Customer, Manager, or Administrator." });

        role = AppRoles.All.Single(existing => string.Equals(existing, role, StringComparison.OrdinalIgnoreCase));
        if (await _userManager.IsInRoleAsync(user, role))
            return NoContent();

        var result = await _userManager.AddToRoleAsync(user, role);
        return result.Succeeded
            ? NoContent()
            : BadRequest(new { errors = result.Errors.Select(error => error.Description) });
    }

    /// <summary>Removes a predefined role from a user.</summary>
    [HttpDelete("{userId}/roles/{role}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RemoveRole(string userId, string role)
    {
        var user = await _userManager.FindByIdAsync(userId);
        if (user is null)
            return NotFound(new { message = "User was not found." });

        if (!AppRoles.All.Contains(role, StringComparer.OrdinalIgnoreCase))
            return BadRequest(new { message = "Unknown role." });

        role = AppRoles.All.Single(existing => string.Equals(existing, role, StringComparison.OrdinalIgnoreCase));
        var result = await _userManager.RemoveFromRoleAsync(user, role);
        return result.Succeeded
            ? NoContent()
            : BadRequest(new { errors = result.Errors.Select(error => error.Description) });
    }
}
