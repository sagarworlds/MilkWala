using MilkWala.Localization;
using MilkWala.Models;

namespace MilkWala.Services.Identity
{
    /// <summary>One row of the vendor's delivery-staff list.</summary>
    public sealed record StaffRow(int Id, string Name, string Mobile, bool IsActive, int RouteCount)
    {
        /// <summary>"2 route(s)" in the current language.</summary>
        public string RouteCountText => string.Format(Strings.FmtStaffRoutes, RouteCount);
    }

    /// <summary>Builds the delivery-staff list the vendor sees.</summary>
    public static class StaffSummaries
    {
        /// <summary>Delivery staff only (customers and the vendor are not staff), active people first, then by name.</summary>
        public static IReadOnlyList<StaffRow> Build(IEnumerable<User> users, IEnumerable<DeliveryRoute> routes)
        {
            var routesPerPerson = routes
                .GroupBy(r => r.AssignedDeliveryBoyId)
                .ToDictionary(g => g.Key, g => g.Count());

            return users
                .Where(u => u.Role == UserRole.DeliveryBoy)
                .OrderByDescending(u => u.IsActive)
                .ThenBy(u => u.Name, StringComparer.OrdinalIgnoreCase)
                .Select(u => new StaffRow(u.Id, u.Name, u.MobileNumber, u.IsActive, routesPerPerson.TryGetValue(u.Id, out var n) ? n : 0))
                .ToList();
        }
    }
}
