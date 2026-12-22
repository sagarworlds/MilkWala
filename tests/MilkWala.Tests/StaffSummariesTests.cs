using MilkWala.Localization;
using MilkWala.Models;
using MilkWala.Services.Identity;
using Xunit;

namespace MilkWala.Tests;

[Collection("Language")]
public class StaffSummariesTests : IDisposable
{
    public StaffSummariesTests() => AppLanguage.Set("en");

    public void Dispose() => AppLanguage.Set("en");

    private static User U(int id, string name, UserRole role = UserRole.DeliveryBoy, bool active = true) =>
        new() { Id = id, Name = name, Role = role, IsActive = active, MobileNumber = "9123456780" };

    [Fact]
    public void Lists_only_delivery_staff_active_first_then_by_name_with_their_route_counts()
    {
        var users = new[] { U(1, "Zoya", active: false), U(2, "Amit"), U(3, "Owner", UserRole.Vendor), U(4, "Bina") };
        var routes = new[]
        {
            new DeliveryRoute { Id = 1, AssignedDeliveryBoyId = 4 },
            new DeliveryRoute { Id = 2, AssignedDeliveryBoyId = 4 },
            new DeliveryRoute { Id = 3, AssignedDeliveryBoyId = 0 },
        };

        var rows = StaffSummaries.Build(users, routes);

        Assert.Equal(new[] { "Amit", "Bina", "Zoya" }, rows.Select(r => r.Name));
        Assert.Equal(new[] { 0, 2, 0 }, rows.Select(r => r.RouteCount));
        Assert.False(rows[2].IsActive);
        Assert.Equal("2 route(s)", rows[1].RouteCountText);
    }

    [Fact]
    public void The_route_count_follows_the_app_language()
    {
        AppLanguage.Set("hi");

        var row = StaffSummaries.Build(new[] { U(1, "Amit") }, new[] { new DeliveryRoute { AssignedDeliveryBoyId = 1 } }).Single();

        Assert.Equal("1 रूट", row.RouteCountText);
    }
}
