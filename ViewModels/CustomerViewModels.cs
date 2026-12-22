using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using MilkWala.Localization;
using MilkWala.Models;
using MilkWala.Services;
using MilkWala.Services.Scheduling;
using MilkWala.Services.Data;
using MilkWala.Services.Identity;
using MilkWala.Services.Reporting;

namespace MilkWala.ViewModels
{
    public partial class CustomerDashboardViewModel : CustomerViewModelBase
    {
        private readonly IDeliveryScheduleService _deliveryScheduler;

        [ObservableProperty]
        private Customer? _currentCustomer;

        [ObservableProperty]
        private Delivery? _todaysDelivery;

        [ObservableProperty]
        private ObservableCollection<Delivery> _todaysDeliveries = new();

        [ObservableProperty]
        private string _todaysDeliveryStatusText = Strings.PendingDelivery;

        [ObservableProperty]
        private decimal _walletBalance;

        [ObservableProperty]
        private decimal _pendingDues;

        [ObservableProperty]
        private double _monthlyLitresDelivered;

        [ObservableProperty]
        private decimal _monthlyTotalAmount;

        [ObservableProperty]
        private ObservableCollection<Delivery> _recentDeliveries = new();

        public CustomerDashboardViewModel(
                LocalDbService dbService,
                SyncEngineService syncEngine,
                LocalizationService localization,
                ILoggerFactory loggerFactory,
                ICurrentUserService currentUser,
                IDeliveryScheduleService deliveryScheduler)
            : base(dbService, syncEngine, localization, loggerFactory, currentUser)
        {
            _deliveryScheduler = deliveryScheduler;
            Title = Strings.CustomerDashboard;
        }

        [RelayCommand]
        public async Task LoadDashboardDataAsync()
        {
            await RunSafeAsync(async () =>
            {
                await DbService.InitAsync();

                await _deliveryScheduler.EnsureDeliveriesAsync(DateTime.Today);
                CurrentCustomer = await RequireCustomerAsync();

                if (CurrentCustomer == null)
                {
                    WalletBalance = 0;
                    PendingDues = 0;
                    TodaysDelivery = null;
                    TodaysDeliveries.Clear();
                    TodaysDeliveryStatusText = Strings.NoDeliveryScheduledToday;
                    MonthlyLitresDelivered = 0;
                    MonthlyTotalAmount = 0;
                    RecentDeliveries.Clear();
                    return;
                }

                WalletBalance = CurrentCustomer.WalletBalance;
                PendingDues = CurrentCustomer.OutstandingBalance;

                var monthDeliveries = await DbService.GetCustomerDeliveriesAsync(CurrentCustomer.Id, DateTime.Today);
                var todayList = monthDeliveries.Where(d => d.DeliveryDate.Date == DateTime.Today)
                    .OrderBy(d => d.SpecialOrderId == 0 ? 0 : 1)
                    .ThenBy(d => d.Id)
                    .ToList();
                TodaysDeliveries.Clear();
                foreach (var d in todayList)
                    TodaysDeliveries.Add(d);

                TodaysDelivery = todayList.FirstOrDefault();

                // Always reassign so a previous customer's / day's status never lingers when there is no delivery today.
                TodaysDeliveryStatusText = TodaysDelivery != null
                    ? string.Format(Strings.FmtTodayDeliverySummary, TodaysDelivery.QuantityLitres, EnumText.For(TodaysDelivery.MilkType), EnumText.For(TodaysDelivery.Status))
                    : Strings.NoDeliveryScheduledToday;

                MonthlyLitresDelivered = DeliveryStats.Litres(monthDeliveries);
                MonthlyTotalAmount = DeliveryStats.Revenue(monthDeliveries);

                // The month list is sorted oldest-first, so take the newest explicitly.
                RecentDeliveries.Clear();
                foreach (var del in DeliveryStats.MostRecent(monthDeliveries, 7))
                {
                    RecentDeliveries.Add(del);
                }
            });
        }
    }

    public partial class CustomerSubscriptionViewModel : CustomerViewModelBase
    {
        private bool _extraMilkTypeInitialized;

        [ObservableProperty]
        private Subscription? _currentSubscription;

        [ObservableProperty]
        private MilkType _selectedMilkType = MilkType.Cow;

        [ObservableProperty]
        private double _quantityLitres = 1.5;

        [ObservableProperty]
        private bool _isPaused;

        [ObservableProperty]
        private DateTime _vacationStartDate = DateTime.Today.AddDays(1);

        [ObservableProperty]
        private DateTime _vacationEndDate = DateTime.Today.AddDays(7);

        // --- extra milk for one day
        [ObservableProperty]
        private DateTime _extraDate = DateTime.Today.AddDays(1);

        [ObservableProperty]
        private MilkType _extraMilkType = MilkType.Cow;

        [ObservableProperty]
        private double _extraLitres = 1.0;

        [ObservableProperty]
        private string _extraInstruction = string.Empty;

        [ObservableProperty]
        private ObservableCollection<SpecialOrder> _upcomingExtras = new();

        /// <summary>Earliest and latest day an extra order can be placed for (the date picker's limits).</summary>
        public DateTime ExtraMinDate => DateTime.Today.AddDays(1);
        public DateTime ExtraMaxDate => DateTime.Today.AddDays(SpecialOrderLedger.MaxDaysAhead);


        public ObservableCollection<MilkType> AvailableMilkTypes { get; } = new()
        {
            MilkType.Cow, MilkType.Buffalo, MilkType.Toned, MilkType.FullCream, MilkType.Organic
        };

        public CustomerSubscriptionViewModel(
                LocalDbService dbService,
                SyncEngineService syncEngine,
                LocalizationService localization,
                ILoggerFactory loggerFactory,
                ICurrentUserService currentUser)
            : base(dbService, syncEngine, localization, loggerFactory, currentUser)
        {
            Title = Strings.ManageSubscription;
        }

        [RelayCommand]
        public async Task LoadSubscriptionAsync()
        {
            await RunSafeAsync(async () =>
            {
                await DbService.InitAsync();
                var customer = await RequireCustomerAsync();
                if (customer == null)
                {
                    CurrentSubscription = null;
                    IsPaused = false;
                    UpcomingExtras.Clear();
                    return;
                }

                var extras = await DbService.GetAllAsync<SpecialOrder>();
                UpcomingExtras.Clear();
                foreach (var order in extras
                    .Where(o => o.CustomerId == customer.Id && o.TargetDate.Date >= DateTime.Today)
                    .OrderBy(o => o.TargetDate))
                {
                    UpcomingExtras.Add(order);
                }

                var subs = await DbService.GetAllAsync<Subscription>();
                CurrentSubscription = subs.Where(s => s.CustomerId == customer.Id).OrderBy(s => s.Id).FirstOrDefault();
                if (CurrentSubscription == null)
                {
                    IsPaused = false;
                    ErrorMessage = Strings.ErrNoSubscriptionYet;
                    return;
                }

                SelectedMilkType = CurrentSubscription.MilkType;
                QuantityLitres = CurrentSubscription.QuantityLitres;
                IsPaused = SubscriptionRules.IsPausedOn(CurrentSubscription, DateTime.Today);
                if (CurrentSubscription.PauseStartDate.HasValue)
                    VacationStartDate = CurrentSubscription.PauseStartDate.Value.Date;
                if (CurrentSubscription.PauseEndDate.HasValue)
                    VacationEndDate = CurrentSubscription.PauseEndDate.Value.Date;

                if (!_extraMilkTypeInitialized)
                {
                    ExtraMilkType = CurrentSubscription.MilkType;
                    _extraMilkTypeInitialized = true;
                }
            });
        }

        [RelayCommand]
        public async Task SaveSubscriptionAsync()
        {
            await RunSafeAsync(async () =>
            {
                if (CurrentSubscription == null)
                {
                    ErrorMessage = Strings.ErrNoSubscriptionToUpdate;
                    return;
                }

                var customer = await RequireCustomerAsync();
                if (customer == null) return;

                var milk = SelectedMilkType;
                var litres = QuantityLitres;
                try
                {
                    // The subscription and the customer's remembered preference change together.
                    await DbService.RunInTransactionAsync(connection =>
                        SubscriptionLedger.SetPlan(connection, customer.Id, milk, litres));
                }
                catch (BusinessRuleException ex)
                {
                    ErrorMessage = ex.Message;
                    return;
                }

                // Reload so the cached subscription is not stale when a vacation hold is saved next.
                await LoadSubscriptionAsync();
                StatusMessage = Strings.SubscriptionSaved;
            });
        }

        [RelayCommand]
        public async Task RequestExtraMilkAsync()
        {
            await RunSafeAsync(async () =>
            {
                var customer = await RequireCustomerAsync();
                if (customer == null) return;

                var milk = ExtraMilkType;
                var litres = ExtraLitres;
                var date = ExtraDate;
                var note = ExtraInstruction;
                try
                {
                    await DbService.RunInTransactionAsync(connection =>
                        SpecialOrderLedger.Request(connection, customer.Id, milk, litres, date, note, DateTime.Today));
                }
                catch (BusinessRuleException ex)
                {
                    ErrorMessage = ex.Message;
                    return;
                }

                ExtraInstruction = string.Empty;
                StatusMessage = string.Format(Strings.FmtExtraBooked, litres, EnumText.For(milk), date);
                await LoadSubscriptionAsync();
            });
        }

        [RelayCommand]
        public async Task CancelExtraOrderAsync(SpecialOrder order)
        {
            await RunSafeAsync(async () =>
            {
                if (order == null) return;

                var customer = await RequireCustomerAsync();
                if (customer == null) return;

                try
                {
                    await DbService.RunInTransactionAsync(connection =>
                        SpecialOrderLedger.Cancel(connection, order.Id, customer.Id, DateTime.Today));
                }
                catch (BusinessRuleException ex)
                {
                    ErrorMessage = ex.Message;
                    return;
                }

                StatusMessage = string.Format(Strings.FmtExtraCancelled, order.TargetDate);
                await LoadSubscriptionAsync();
            });
        }

        partial void OnVacationStartDateChanged(DateTime value)
        {
            if (VacationEndDate.Date < value.Date)
                VacationEndDate = value.Date;
        }

        [RelayCommand]
        public async Task ApplyVacationHoldAsync()
        {
            await RunSafeAsync(async () =>
            {
                if (CurrentSubscription == null)
                {
                    ErrorMessage = Strings.ErrNoSubscriptionToUpdate;
                    return;
                }

                var customer = await RequireCustomerAsync();
                if (customer == null) return;

                var start = VacationStartDate.Date;
                var end = VacationEndDate.Date;
                if (end < start)
                {
                    ErrorMessage = Strings.ErrVacationDateOrder;
                    return;
                }
                if (end < DateTime.Today)
                {
                    ErrorMessage = Strings.ErrVacationPast;
                    return;
                }

                var subscriptionId = CurrentSubscription.Id;
                await DbService.RunInTransactionAsync(connection =>
                {
                    var stored = connection.Find<Subscription>(subscriptionId)
                        ?? throw new RecordNotFoundException(nameof(Subscription), subscriptionId);
                    stored.IsPaused = true;
                    stored.PauseStartDate = start;
                    stored.PauseEndDate = end;
                    stored.UpdatedAt = DateTime.UtcNow;
                    connection.Update(stored);
                    SyncQueueWriter.Enqueue(connection, stored, SyncOperation.Update);
                });

                await LoadSubscriptionAsync();
                StatusMessage = string.Format(Strings.FmtVacationApplied, start, end);
            });
        }

        [RelayCommand]
        public async Task ResumeDeliveryAsync()
        {
            await RunSafeAsync(async () =>
            {
                if (CurrentSubscription == null)
                {
                    ErrorMessage = Strings.ErrNoSubscriptionToUpdate;
                    return;
                }

                var customer = await RequireCustomerAsync();
                if (customer == null) return;

                var subscriptionId = CurrentSubscription.Id;
                await DbService.RunInTransactionAsync(connection =>
                {
                    var stored = connection.Find<Subscription>(subscriptionId)
                        ?? throw new RecordNotFoundException(nameof(Subscription), subscriptionId);
                    stored.IsPaused = false;
                    stored.PauseStartDate = null;
                    stored.PauseEndDate = null;
                    stored.UpdatedAt = DateTime.UtcNow;
                    connection.Update(stored);
                    SyncQueueWriter.Enqueue(connection, stored, SyncOperation.Update);
                });

                await LoadSubscriptionAsync();
                StatusMessage = Strings.SubscriptionResumed;
            });
        }
    }

    public partial class CustomerCalendarViewModel : CustomerViewModelBase
    {
        [ObservableProperty]
        private DateTime _selectedMonth = DateTime.Today;

        [ObservableProperty]
        private ObservableCollection<Delivery> _calendarDeliveries = new();

        [ObservableProperty]
        private int _totalDeliveredDays;

        [ObservableProperty]
        private int _totalSkippedDays;

        [ObservableProperty]
        private double _totalLitres;

        public CustomerCalendarViewModel(
                LocalDbService dbService,
                SyncEngineService syncEngine,
                LocalizationService localization,
                ILoggerFactory loggerFactory,
                ICurrentUserService currentUser)
            : base(dbService, syncEngine, localization, loggerFactory, currentUser)
        {
            Title = Strings.Calendar;
        }

        [RelayCommand]
        public async Task LoadCalendarAsync()
        {
            await RunSafeAsync(() => LoadCalendarForMonthAsync(SelectedMonth));
        }

        private async Task LoadCalendarForMonthAsync(DateTime month)
        {
            await DbService.InitAsync();

            var customer = await RequireCustomerAsync();
            if (customer == null)
            {
                CalendarDeliveries.Clear();
                TotalDeliveredDays = 0;
                TotalSkippedDays = 0;
                TotalLitres = 0;
                return;
            }

            var list = await DbService.GetCustomerDeliveriesAsync(customer.Id, month);
            SelectedMonth = month;
            CalendarDeliveries.Clear();
            foreach (var d in list)
            {
                CalendarDeliveries.Add(d);
            }

            TotalDeliveredDays = list.Where(d => DeliveryStats.IsFulfilled(d.Status)).Select(d => d.DeliveryDate.Date).Distinct().Count();
            TotalSkippedDays = list.Where(d => d.Status == DeliveryStatus.Skipped || d.Status == DeliveryStatus.Holiday).Select(d => d.DeliveryDate.Date).Distinct().Count();
            TotalLitres = DeliveryStats.Litres(list);
        }

        [RelayCommand]
        public async Task PreviousMonthAsync()
        {
            await RunSafeAsync(() => LoadCalendarForMonthAsync(SelectedMonth.AddMonths(-1)));
        }

        [RelayCommand]
        public async Task NextMonthAsync()
        {
            await RunSafeAsync(() => LoadCalendarForMonthAsync(SelectedMonth.AddMonths(1)));
        }
    }

    public partial class CustomerWalletViewModel : CustomerViewModelBase
    {
        [ObservableProperty]
        private decimal _balance;

        [ObservableProperty]
        private decimal _rechargeAmount = 500;

        [ObservableProperty]
        private ObservableCollection<WalletTransaction> _transactions = new();


        public CustomerWalletViewModel(
                LocalDbService dbService,
                SyncEngineService syncEngine,
                LocalizationService localization,
                ILoggerFactory loggerFactory,
                ICurrentUserService currentUser)
            : base(dbService, syncEngine, localization, loggerFactory, currentUser)
        {
            Title = Strings.WalletPayments;
        }

        [RelayCommand]
        public async Task LoadWalletAsync()
        {
            await RunSafeAsync(async () =>
            {
                await DbService.InitAsync();
                var customer = await RequireCustomerAsync();
                if (customer == null)
                {
                    Balance = 0;
                    Transactions.Clear();
                    return;
                }

                Balance = customer.WalletBalance;

                var txs = await DbService.GetAllAsync<WalletTransaction>();
                Transactions.Clear();
                foreach (var tx in txs
                    .Where(t => t.CustomerId == customer.Id)
                    .OrderByDescending(t => t.Date)
                    .ThenByDescending(t => t.Id))
                {
                    Transactions.Add(tx);
                }
            });
        }

        [RelayCommand]
        public async Task AddMoneyAsync(string? presetAmount = null)
        {
            await RunSafeAsync(async () =>
            {
                decimal amount;
                if (!string.IsNullOrWhiteSpace(presetAmount))
                {
                    if (!decimal.TryParse(presetAmount, NumberStyles.Number, CultureInfo.InvariantCulture, out amount) || amount <= 0)
                    {
                        ErrorMessage = Strings.ErrPaymentPositive;
                        return;
                    }
                    RechargeAmount = amount;
                }
                else
                {
                    amount = RechargeAmount;
                    if (amount <= 0)
                    {
                        ErrorMessage = Strings.ErrPaymentPositive;
                        return;
                    }
                }

                await DbService.InitAsync();

                var customer = await RequireCustomerAsync();
                if (customer == null) return;

                var reference = $"TXN{Random.Shared.Next(1000, 9999)}";

                // Credits the wallet, records the collection for the vendor and pays off any dues, all together.
                WalletLedger.RechargeResult? result = null;
                await DbService.RunInTransactionAsync(connection =>
                {
                    result = WalletLedger.Recharge(
                        connection, customer.Id, amount, PaymentMode.UPI, reference,
                        $"Online Recharge via UPI (Ref: {reference})");
                });

                Balance = result!.BalanceAfter;
                StatusMessage = result.DuesCleared > 0
                    ? string.Format(Strings.FmtWalletAddedDues, amount, result.DuesCleared)
                    : string.Format(Strings.FmtWalletAdded, amount);
                await LoadWalletAsync();
            });
        }
    }

    public partial class CustomerComplaintsViewModel : CustomerViewModelBase
    {
        [ObservableProperty]
        private ComplaintCategory _selectedCategory = ComplaintCategory.Quality;

        [ObservableProperty]
        private string _subject = string.Empty;

        [ObservableProperty]
        private string _description = string.Empty;


        [ObservableProperty]
        private ObservableCollection<Complaint> _complaints = new();

        public ObservableCollection<ComplaintCategory> Categories { get; } = new()
        {
            ComplaintCategory.Quality,
            ComplaintCategory.DeliveryNotReceived,
            ComplaintCategory.WrongQuantity,
            ComplaintCategory.Billing,
            ComplaintCategory.GeneralFeedback
        };

        public CustomerComplaintsViewModel(
                LocalDbService dbService,
                SyncEngineService syncEngine,
                LocalizationService localization,
                ILoggerFactory loggerFactory,
                ICurrentUserService currentUser)
            : base(dbService, syncEngine, localization, loggerFactory, currentUser)
        {
            Title = Strings.Complaints;
        }

        [RelayCommand]
        public async Task LoadComplaintsAsync()
        {
            await RunSafeAsync(async () =>
            {
                await DbService.InitAsync();
                var list = await DbService.GetAllAsync<Complaint>();
                Complaints.Clear();
                var customer = await RequireCustomerAsync();
                if (customer == null) return;

                foreach (var c in list.Where(x => x.CustomerId == customer.Id).OrderByDescending(x => x.CreatedAt))
                {
                    Complaints.Add(c);
                }
            });
        }

        [RelayCommand]
        public async Task SubmitComplaintAsync()
        {
            await RunSafeAsync(async () =>
            {
                if (string.IsNullOrWhiteSpace(Subject) || string.IsNullOrWhiteSpace(Description))
                {
                    ErrorMessage = Strings.ErrComplaintFields;
                    return;
                }

                var customer = await RequireCustomerAsync();
                if (customer == null) return;

                var complaint = new Complaint
                {
                    CustomerId = customer.Id,
                    CustomerName = customer.Name,
                    Category = SelectedCategory,
                    Subject = Subject.Trim(),
                    Description = Description.Trim(),
                    Status = ComplaintStatus.Open,
                    CreatedAt = DateTime.Now
                };

                await DbService.InsertWithSyncAsync(complaint);

                Subject = string.Empty;
                Description = string.Empty;
                StatusMessage = string.Format(Strings.FmtComplaintRegistered, complaint.Id);

                await LoadComplaintsAsync();
            });
        }
    }
}
