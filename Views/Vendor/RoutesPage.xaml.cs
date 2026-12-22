using Microsoft.Maui.Controls;
using MilkWala.Localization;
using MilkWala.Services.Identity;
using MilkWala.ViewModels;

namespace MilkWala.Views.Vendor
{
    public partial class RoutesPage : ContentPage
    {
        private readonly VendorRoutesViewModel _vm;

        public RoutesPage(VendorRoutesViewModel viewModel)
        {
            InitializeComponent();
            BindingContext = _vm = viewModel;
        }

        protected override async void OnAppearing()
        {
            base.OnAppearing();
            await _vm.LoadAsync();
        }

        private void OnEditRouteClicked(object? sender, EventArgs e)
        {
            if ((sender as BindableObject)?.BindingContext is RouteSummary route)
                _vm.EditRouteCommand.Execute(route);
        }

        // Switching someone off takes their deliveries away from them, so confirm first (bringing them back needs no prompt).
        private async void OnToggleStaffClicked(object? sender, EventArgs e)
        {
            if ((sender as BindableObject)?.BindingContext is not StaffRow person)
                return;

            if (person.IsActive)
            {
                bool confirmed = await DisplayAlertAsync(
                    Strings.DeliveryStaffTitle,
                    string.Format(Strings.FmtDeactivateStaffConfirm, person.Name),
                    Strings.BoolDeactivateActivate.Split('|')[0],
                    Strings.Cancel);
                if (!confirmed)
                    return;
            }

            await _vm.ToggleStaffActiveCommand.ExecuteAsync(person);
        }

        // Deleting cannot be undone, so ask first.
        private async void OnDeleteClicked(object? sender, EventArgs e)
        {
            if ((sender as BindableObject)?.BindingContext is not RouteSummary route)
                return;

            bool confirmed = await DisplayAlertAsync(
                Strings.DeleteThisRoute,
                string.Format(Strings.FmtDeleteRouteConfirm, route.RouteName) + " " + Strings.RoutesThatStillHaveCustomersCannot,
                Strings.Delete,
                Strings.Cancel);

            if (confirmed)
                await _vm.DeleteRouteCommand.ExecuteAsync(route);
        }
    }
}
