using System.ComponentModel.DataAnnotations;

namespace OnlineShop.REST.Models;

public sealed class RoleAssignmentModel
{
    [Required, StringLength(32)]
    public string Role { get; set; } = string.Empty;
}
