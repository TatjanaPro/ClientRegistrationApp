using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.RazorPages;
using TravelBookingSystem.Models;
using Microsoft.AspNetCore.Authorization;

namespace TravelBookingSystem.Pages.Admin.Customers.Index;

[Authorize(Roles = "Admin")]
public class IndexModel : PageModel
{
    private readonly UserManager<ApplicationUser> _userManager;

    public IndexModel(UserManager<ApplicationUser> userManager)
    {
        _userManager = userManager;
    }

    public IList<ApplicationUser> Customers { get; set; }
        = new List<ApplicationUser>();

    public async Task OnGetAsync()
    {
        Customers = _userManager.Users
            .OrderBy(u => u.LastName)
            .ToList();
    }
}