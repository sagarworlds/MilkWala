using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using MilkWala.Localization;
using MilkWala.Models;
using MilkWala.Services;
using MilkWala.Services.Data;
using MilkWala.Services.Identity;

namespace MilkWala.ViewModels
{
    /// <summary>The vendor's routes, delivery staff and which customers are on which route.</summary>
    public partial class VendorRoutesViewModel : BaseViewModel
    {
        // Pickers need a real item for "nobody" / "no route", so these stand in for id 0. Created on use so they
        // are in the current language (a static field would keep the language it was first created in).
        private static User NoStaff => new() { Id = 0, Name = Strings.PickerUnassigned };
        private static RouteSummary NoRoute => new(0, Strings.PickerNoRoute, string.Empty, string.Empty, 0);

        [ObservableProperty]
        private ObservableCollection<RouteSummary> _routes = new();

        [ObservableProperty]
        private ObservableCollection<RouteSummary> _routeChoices = new();

        [ObservableProperty]
        private ObservableCollection<RouteSummary> _moveTargets = new();

        [ObservableProperty]
        private ObservableCollection<User> _staffChoices = new();

        [ObservableProperty]
        private ObservableCollection<Customer> _customers = new();

        [ObservableProperty]
        private ObservableCollection<StaffRow> _staffList = new();

        [ObservableProperty]
        private bool _hasNoStaff = true;

        // --- add or edit a route (the same form does both, like the customer form)
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsEditingRoute))]
        [NotifyPropertyChangedFor(nameof(RouteFormTitle))]
        [NotifyPropertyChangedFor(nameof(RouteSubmitText))]
        [NotifyPropertyChangedFor(nameof(EditingRouteHint))]
        private RouteSummary? _editingRoute;

        [ObservableProperty]
        private string _newRouteName = string.Empty;

        [ObservableProperty]
        private string _newRouteArea = string.Empty;

        [ObservableProperty]
        private User? _newRouteStaff;

        // --- assign staff to a route
        [ObservableProperty]
        private RouteSummary? _assignRoute;

        [ObservableProperty]
        private User? _assignStaff;

        // --- add delivery staff
        [ObservableProperty]
        private string _newStaffName = string.Empty;

        [ObservableProperty]
        private string _newStaffMobile = string.Empty;

        // --- move a customer
        [ObservableProperty]
        private Customer? _moveCustomer;

        [ObservableProperty]
        private RouteSummary? _moveTarget;

        /// <summary>True while an existing route is being edited instead of a new one added.</summary>
        public bool IsEditingRoute => EditingRoute != null;
        public string RouteFormTitle => IsEditingRoute ? Strings.EditRouteTitle : Strings.AddARoute;
        public string RouteSubmitText => IsEditingRoute ? Strings.SaveChangesButton : Strings.AddRoute;
        public string EditingRouteHint => EditingRoute == null ? string.Empty : string.Format(Strings.FmtEditingRoute, EditingRoute.RouteName);

        public VendorRoutesViewModel(
            LocalDbService dbService,
            SyncEngineService syncEngine,
            LocalizationService localization,
            ILoggerFactory loggerFactory)
            : base(dbService, syncEngine, localization, loggerFactory)
        {
            Title = Strings.RoutesDeliveryStaff;
        }

        [RelayCommand]
        public async Task LoadAsync()
        {
            await RunSafeAsync(async () =>
            {
                await DbService.InitAsync();

                var routes = await DbService.GetAllAsync<DeliveryRoute>();
                var users = await DbService.GetAllAsync<User>();
                var customers = await DbService.GetAllAsync<Customer>();

                var summaries = RouteSummaries.Build(routes, users, customers);
                var staff = users.Where(u => u.Role == UserRole.DeliveryBoy && u.IsActive).OrderBy(u => u.Name);

                // Keep what the vendor had picked (by id), because every reload creates new objects.
                int? assignRouteId = AssignRoute?.Id, moveCustomerId = MoveCustomer?.Id, moveTargetId = MoveTarget?.Id;
                int? assignStaffId = AssignStaff?.Id, newRouteStaffId = NewRouteStaff?.Id;

                var noRoute = NoRoute;
                var noStaff = NoStaff;

                Replace(Routes, summaries);
                Replace(RouteChoices, summaries);
                Replace(MoveTargets, summaries.Prepend(noRoute));
                Replace(StaffChoices, staff.Prepend(noStaff));
                Replace(Customers, customers.OrderBy(c => c.Name));
                Replace(StaffList, StaffSummaries.Build(users, routes));
                HasNoStaff = StaffList.Count == 0;

                NewRouteStaff = StaffChoices.FirstOrDefault(u => u.Id == newRouteStaffId) ?? noStaff;
                AssignStaff = StaffChoices.FirstOrDefault(u => u.Id == assignStaffId) ?? noStaff;
                AssignRoute = RouteChoices.FirstOrDefault(r => r.Id == assignRouteId) ?? RouteChoices.FirstOrDefault();
                MoveCustomer = Customers.FirstOrDefault(c => c.Id == moveCustomerId) ?? Customers.FirstOrDefault();
                MoveTarget = MoveTargets.FirstOrDefault(r => r.Id == moveTargetId) ?? MoveTargets.FirstOrDefault();
            });
        }

        /// <summary>Adds a new route, or saves the edits when an existing route is being edited.</summary>
        [RelayCommand]
        public Task SaveRouteAsync()
        {
            var name = NewRouteName;
            var area = NewRouteArea;

            if (EditingRoute is { } editing)
            {
                return RunRuleAsync(
                    connection => RouteLedger.Update(connection, editing.Id, name, area),
                    () =>
                    {
                        StatusMessage = string.Format(Strings.FmtRouteUpdated, name.Trim());
                        ClearRouteForm();
                    });
            }

            var staffId = NewRouteStaff?.Id ?? 0;
            return RunRuleAsync(
                connection => RouteLedger.AddRoute(connection, name, area, staffId),
                () =>
                {
                    StatusMessage = string.Format(Strings.FmtRouteAdded, name.Trim());
                    ClearRouteForm();
                });
        }

        /// <summary>Loads a route into the form so its name and area can be changed.</summary>
        [RelayCommand]
        public void EditRoute(RouteSummary route)
        {
            if (route == null)
                return;

            EditingRoute = route;
            NewRouteName = route.RouteName;
            NewRouteArea = route.AreaDescription;
            StatusMessage = string.Empty;
            ErrorMessage = string.Empty;
        }

        [RelayCommand]
        public void CancelEditRoute() => ClearRouteForm();

        private void ClearRouteForm()
        {
            EditingRoute = null;
            NewRouteName = string.Empty;
            NewRouteArea = string.Empty;
        }

        /// <summary>Switches a delivery person off (they no longer see or mark deliveries) or back on.</summary>
        [RelayCommand]
        public Task ToggleStaffActiveAsync(StaffRow person)
        {
            if (person == null)
                return Task.CompletedTask;

            bool activate = !person.IsActive;
            return RunRuleAsync(
                connection => StaffLedger.SetActive(connection, person.Id, activate),
                () => StatusMessage = string.Format(activate ? Strings.FmtStaffReactivatedMsg : Strings.FmtStaffDeactivatedMsg, person.Name));
        }

        [RelayCommand]
        public Task AssignStaffAsync()
        {
            if (AssignRoute == null)
            {
                StatusMessage = string.Empty;
                ErrorMessage = Strings.ErrPickRoute;
                return Task.CompletedTask;
            }

            var route = AssignRoute;
            var staff = AssignStaff ?? NoStaff;
            return RunRuleAsync(
                connection => RouteLedger.AssignStaff(connection, route.Id, staff.Id),
                () => StatusMessage = staff.Id == 0
                    ? string.Format(Strings.FmtRouteNobody, route.RouteName)
                    : string.Format(Strings.FmtStaffRunsRoute, staff.Name, route.RouteName));
        }

        [RelayCommand]
        public Task AddStaffAsync()
        {
            var name = NewStaffName;
            var mobile = NewStaffMobile;
            return RunRuleAsync(
                connection => StaffLedger.AddDeliveryStaff(connection, name, mobile),
                () =>
                {
                    StatusMessage = string.Format(Strings.FmtStaffAdded, name.Trim());
                    NewStaffName = string.Empty;
                    NewStaffMobile = string.Empty;
                });
        }

        [RelayCommand]
        public Task MoveCustomerAsync()
        {
            if (MoveCustomer == null || MoveTarget == null)
            {
                StatusMessage = string.Empty;
                ErrorMessage = Strings.ErrPickCustomerRoute;
                return Task.CompletedTask;
            }

            var customer = MoveCustomer;
            var target = MoveTarget;
            return RunRuleAsync(
                connection => RouteLedger.MoveCustomer(connection, customer.Id, target.Id),
                () => StatusMessage = target.Id == 0
                    ? string.Format(Strings.FmtCustomerNoRoute, customer.Name)
                    : string.Format(Strings.FmtCustomerMoved, customer.Name, target.RouteName));
        }

        [RelayCommand]
        public Task DeleteRouteAsync(RouteSummary route)
        {
            if (route == null)
                return Task.CompletedTask;

            return RunRuleAsync(
                connection => RouteLedger.DeleteRoute(connection, route.Id),
                () =>
                {
                    StatusMessage = string.Format(Strings.FmtRouteDeleted, route.RouteName);
                    if (EditingRoute?.Id == route.Id)
                        ClearRouteForm(); // the route being edited no longer exists
                });
        }

        /// <summary>
        /// Runs a rule-checked change in one transaction. A broken rule is shown to the vendor as an error;
        /// on success the message is set, then the lists reload so every picker shows the new state.
        /// </summary>
        private async Task RunRuleAsync(Action<SQLite.SQLiteConnection> change, Action onSuccess)
        {
            await RunSafeAsync(async () =>
            {
                try
                {
                    await DbService.RunInTransactionAsync(change);
                }
                catch (BusinessRuleException ex)
                {
                    ErrorMessage = ex.Message;
                    return;
                }

                onSuccess();
                await LoadAsync();
            });
        }

        private static void Replace<T>(ObservableCollection<T> target, IEnumerable<T> items)
        {
            target.Clear();
            foreach (var item in items)
                target.Add(item);
        }
    }
}
