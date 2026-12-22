using Microsoft.Maui.Controls;
using Microsoft.Maui.Storage;
using MilkWala.Models;
using MilkWala.Services.Identity;
using MilkWala.Views.Vendor;

namespace MilkWala
{
    public partial class AppShell : Shell
    {
        public static bool TryResolveActiveRole(out UserRole role)
        {
            string stored = Preferences.Default.Get(SessionKeys.ActiveRole, string.Empty);
            return Enum.TryParse(stored, ignoreCase: false, out role);
        }

        public AppShell()
        {
            InitializeComponent();

            // Pushed from the Customers page (not a tab).
            Routing.RegisterRoute("routes", typeof(RoutesPage));

            var role = TryResolveActiveRole(out var parsed) ? parsed : UserRole.Customer;
            CurrentItem = role switch
            {
                UserRole.Vendor => VendorTabBar,
                UserRole.DeliveryBoy => DeliveryTabBar,
                _ => CustomerTabBar
            };
        }
    }
}
