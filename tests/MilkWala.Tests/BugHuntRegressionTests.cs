using MilkWala.Helpers;
using MilkWala.Models;
using MilkWala.Services.Data;
using MilkWala.Services.Identity;
using MilkWala.Services.Reporting;
using MilkWala.Services.Scheduling;
using Xunit;

namespace MilkWala.Tests;

public class BugHuntRegressionTests
{
    private static readonly DateTime Day = new(2026, 11, 5);

    [Theory]
    [InlineData("00919876543210", "9876543210")]
    [InlineData("+91 98765 43210", "9876543210")]
    [InlineData("09876543210", "9876543210")]
    [InlineData("९८७६५४३२१०", "")]
    [InlineData("987654321²", "")]
    [InlineData("+1 98765 43210", "")]
    [InlineData("999999876543210", "")]
    public void MobileNumber_Normalize_accepts_only_valid_ascii_indian_numbers(string input, string expected)
    {
        Assert.Equal(expected, MobileNumber.Normalize(input));
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(1e30)]
    public void ProcurementLedger_rejects_non_finite_or_huge_litres_without_writing(double litres)
    {
        using var db = new TestDb();
        var supplier = db.AddSupplier(100m);

        Assert.Throws<ArgumentOutOfRangeException>(() => ProcurementLedger.Record(db.Connection, supplier.Id, litres, 4.5, 8.5, 44m, Day));
        Assert.Equal(0, db.Count<MilkProcurement>());
        Assert.Equal(0, db.Count<SyncQueueItem>());
        Assert.Equal(100m, db.Connection.Get<FarmerSupplier>(supplier.Id).OutstandingPayout);
    }

    [Theory]
    [InlineData(-5, 8.5, 44)]
    [InlineData(0, 8.5, 44)]
    [InlineData(16, 8.5, 44)]
    [InlineData(double.NaN, 8.5, 44)]
    [InlineData(4.5, -1, 44)]
    [InlineData(4.5, 16, 44)]
    [InlineData(4.5, double.NaN, 44)]
    [InlineData(4.5, 8.5, 0)]
    [InlineData(4.5, 8.5, -10)]
    public void ProcurementLedger_rejects_invalid_fat_snf_or_rate(double fat, double snf, decimal rate)
    {
        using var db = new TestDb();
        var supplier = db.AddSupplier();

        Assert.Throws<BusinessRuleException>(() => ProcurementLedger.Record(db.Connection, supplier.Id, 10, fat, snf, rate, Day));
        Assert.Equal(0, db.Count<MilkProcurement>());
    }

    [Fact]
    public void SupplierLedger_Pay_does_not_phantom_settle_after_negative_purchase()
    {
        using var db = new TestDb();
        var supplier = db.AddSupplier(outstandingPayout: 500m);
        var negative = new MilkProcurement { SupplierId = supplier.Id, Date = Day.AddDays(-2), Litres = 100, RatePerLitre = -5m, IsPaid = false };
        var positive = new MilkProcurement { SupplierId = supplier.Id, Date = Day.AddDays(-1), Litres = 20, RatePerLitre = 50m, IsPaid = false };
        db.Connection.Insert(negative);
        db.Connection.Insert(positive);

        db.InTransaction(c => SupplierLedger.Pay(c, supplier.Id, 500m));

        var storedPos = db.Connection.Get<MilkProcurement>(positive.Id);
        Assert.Equal(500m, storedPos.AmountPaid);
        Assert.False(storedPos.IsPaid);
        Assert.Equal(0m, db.Connection.Get<FarmerSupplier>(supplier.Id).OutstandingPayout);
    }

    [Fact]
    public void Currency_totals_round_to_two_decimals_so_farmer_balances_settle_cleanly()
    {
        using var db = new TestDb();
        var supplier = db.AddSupplier();

        MilkProcurement proc = null!;
        db.InTransaction(c => proc = ProcurementLedger.Record(c, supplier.Id, 1.5, 4.325, 8.5, 43.65m, Day));
        Assert.Equal(65.48m, proc.TotalAmount);

        var result = default(SupplierLedger.PayoutResult)!;
        db.InTransaction(c => result = SupplierLedger.Pay(c, supplier.Id, 65.48m));
        Assert.Equal(1, result.PurchasesSettled);
        Assert.Equal(0m, db.Connection.Get<FarmerSupplier>(supplier.Id).OutstandingPayout);
        Assert.True(db.Connection.Get<MilkProcurement>(proc.Id).IsPaid);

        var delivery = new Delivery { QuantityLitres = 1.5, RatePerLitre = 62.55m };
        Assert.Equal(93.83m, delivery.TotalPrice);
    }

    [Fact]
    public void DeliveryLedger_refuses_changing_holiday_rows_and_clamps_negative_dues_on_reverse()
    {
        using var db = new TestDb();
        var customer = db.AddCustomer(0m);
        var holiday = db.AddDelivery(customer, 0, 62m, DeliveryStatus.Holiday, Day);

        Assert.Throws<BusinessRuleException>(() =>
            db.InTransaction(c => DeliveryLedger.ChangeStatus(c, holiday.Id, DeliveryStatus.Delivered, Day)));
        Assert.Throws<BusinessRuleException>(() =>
            db.InTransaction(c => DeliveryLedger.ChangeStatus(c, holiday.Id, DeliveryStatus.Skipped, Day)));

        var billed = db.AddDelivery(customer, 1, 100m, DeliveryStatus.Pending, Day);
        db.InTransaction(c => DeliveryLedger.ChangeStatus(c, billed.Id, DeliveryStatus.Delivered, Day));
        var storedCust = db.Reload(customer);
        storedCust.OutstandingBalance = -20m;
        db.Connection.Update(storedCust);

        DeliveryChange reversed = null!;
        db.InTransaction(c => reversed = DeliveryLedger.ChangeStatus(c, billed.Id, DeliveryStatus.Skipped, Day));
        Assert.Equal(0m, reversed.DuesReduced);
        Assert.Equal(100m, reversed.RefundedToWallet);
        Assert.Equal(100m, db.Reload(customer).WalletBalance);
    }

    [Fact]
    public void DeliveryPlanner_does_not_duplicate_when_milk_type_changes_mid_day()
    {
        var customer = new Customer { Id = 1, Name = "Rahul", IsActive = true };
        var prices = new[]
        {
            new Product { MilkType = MilkType.Cow, PricePerLitre = 62m },
            new Product { MilkType = MilkType.Buffalo, PricePerLitre = 76m }
        };
        var sub = new Subscription { Id = 10, CustomerId = 1, MilkType = MilkType.Cow, QuantityLitres = 1.5, StartDate = Day.AddDays(-5) };
        var first = DeliveryPlanner.Plan(Day, new[] { sub }, new[] { customer }, prices, Array.Empty<Delivery>());
        var firstDelivery = Assert.Single(first.NewDeliveries);
        Assert.Equal(10, firstDelivery.SubscriptionId);

        sub.MilkType = MilkType.Buffalo;
        var second = DeliveryPlanner.Plan(Day, new[] { sub }, new[] { customer }, prices, first.NewDeliveries);
        Assert.Empty(second.NewDeliveries);
    }

    [Fact]
    public void DeliveryPlanner_skips_zero_and_non_finite_without_consuming_slot()
    {
        var customer = new Customer { Id = 1, Name = "Rahul", IsActive = true };
        var prices = new[] { new Product { MilkType = MilkType.Cow, PricePerLitre = 62m } };
        var subs = new[]
        {
            new Subscription { CustomerId = 1, MilkType = MilkType.Cow, QuantityLitres = 0, StartDate = Day.AddDays(-5) },
            new Subscription { CustomerId = 1, MilkType = MilkType.Cow, QuantityLitres = double.NaN, StartDate = Day.AddDays(-5) },
            new Subscription { CustomerId = 1, MilkType = MilkType.Cow, QuantityLitres = 2.0, StartDate = Day.AddDays(-5) }
        };
        var orders = new[]
        {
            new SpecialOrder { Id = 1, CustomerId = 1, MilkType = MilkType.Cow, ExtraQuantityLitres = double.PositiveInfinity, TargetDate = Day, IsApproved = true }
        };

        var plan = DeliveryPlanner.Plan(Day, subs, new[] { customer }, prices, Array.Empty<Delivery>(), orders);
        var d = Assert.Single(plan.NewDeliveries);
        Assert.Equal(2.0, d.QuantityLitres);
    }

    [Fact]
    public void DemandForecaster_deduplicates_and_ignores_invalid_quantities()
    {
        var customers = new[] { new Customer { Id = 1, IsActive = true } };
        var subs = new[]
        {
            new Subscription { CustomerId = 1, MilkType = MilkType.Cow, QuantityLitres = 1.5, StartDate = Day.AddDays(-5) },
            new Subscription { CustomerId = 1, MilkType = MilkType.Cow, QuantityLitres = 3.0, StartDate = Day.AddDays(-5) },
            new Subscription { CustomerId = 1, MilkType = MilkType.Buffalo, QuantityLitres = -2.0, StartDate = Day.AddDays(-5) }
        };
        var orders = new[]
        {
            new SpecialOrder { CustomerId = 1, MilkType = MilkType.Cow, ExtraQuantityLitres = double.NaN, TargetDate = Day, IsApproved = true }
        };

        var forecast = DemandForecaster.Forecast(Day, subs, customers, orders);
        Assert.Equal(1.5, forecast.Single(f => f.MilkType == MilkType.Cow).PredictedRequiredLitres);
        Assert.Equal(0, forecast.Single(f => f.MilkType == MilkType.Buffalo).PredictedRequiredLitres);
    }

    [Fact]
    public void SpecialOrderLedger_rejects_nan_and_inactive_customers_and_cleans_up_pending_delivery_on_cancel()
    {
        using var db = new TestDb();
        var active = db.AddCustomer(0m);
        var inactive = db.AddCustomer(0m);
        inactive.IsActive = false;
        db.Connection.Update(inactive);

        Assert.Throws<BusinessRuleException>(() => SpecialOrderLedger.Request(db.Connection, active.Id, MilkType.Cow, double.NaN, Day.AddDays(1), null, Day));
        Assert.Throws<BusinessRuleException>(() => SpecialOrderLedger.Request(db.Connection, inactive.Id, MilkType.Cow, 1, Day.AddDays(1), null, Day));

        SpecialOrder order = null!;
        db.InTransaction(c => order = SpecialOrderLedger.Request(c, active.Id, MilkType.Cow, 2, Day.AddDays(1), null, Day));
        var pending = new Delivery { CustomerId = active.Id, DeliveryDate = Day.AddDays(1), MilkType = MilkType.Cow, QuantityLitres = 2, RatePerLitre = 62m, SpecialOrderId = order.Id, Status = DeliveryStatus.Pending };
        db.Connection.Insert(pending);

        db.InTransaction(c => SpecialOrderLedger.Cancel(c, order.Id, active.Id, Day));
        Assert.Equal(0, db.Count<SpecialOrder>());
        Assert.Equal(0, db.Count<Delivery>());
    }

    [Fact]
    public void CustomerLookup_blocks_inactive_users_and_customers_without_fallback()
    {
        var users = new[] { new User { Id = 1, MobileNumber = "9876543210", Role = UserRole.Customer, IsActive = false } };
        var customers = new[]
        {
            new Customer { Id = 1, UserId = 1, Mobile = "9876543210", IsActive = true },
            new Customer { Id = 2, UserId = 0, Mobile = "9822110033", IsActive = false }
        };

        Assert.Null(CustomerLookup.Find("9876543210", users, customers));
        Assert.Null(CustomerLookup.Find("9822110033", users, customers));
    }

    [Fact]
    public void RouteAssignment_ignores_zero_or_negative_delivery_user_id()
    {
        var routes = new[] { new DeliveryRoute { Id = 1, RouteName = "Unassigned", AssignedDeliveryBoyId = 0 } };
        Assert.Empty(RouteAssignment.RoutesFor(0, routes));
        Assert.Empty(RouteAssignment.RoutesFor(-1, routes));
    }

    [Fact]
    public void StatementFormatter_counts_distinct_days_not_rows()
    {
        var customer = new Customer { Name = "Rahul", Mobile = "9876543210" };
        var deliveries = new[]
        {
            new Delivery { DeliveryDate = Day, QuantityLitres = 1.5, RatePerLitre = 62m, MilkType = MilkType.Cow, Status = DeliveryStatus.Delivered },
            new Delivery { DeliveryDate = Day, QuantityLitres = 1.0, RatePerLitre = 62m, MilkType = MilkType.Cow, Status = DeliveryStatus.Extra, SpecialOrderId = 1 },
            new Delivery { DeliveryDate = Day.AddDays(1), QuantityLitres = 0, RatePerLitre = 62m, MilkType = MilkType.Cow, Status = DeliveryStatus.Skipped },
            new Delivery { DeliveryDate = Day.AddDays(1), QuantityLitres = 0, RatePerLitre = 76m, MilkType = MilkType.Buffalo, Status = DeliveryStatus.Holiday }
        };

        var text = StatementFormatter.Build(customer, deliveries, Day);
        Assert.Contains("Days delivered: 1", text);
        Assert.Contains("Days skipped / on hold: 1", text);
    }

    [Fact]
    public void SubscriptionLedger_and_SupplierLedger_reject_nan_and_infinity()
    {
        using var db = new TestDb();
        var customer = db.AddCustomer(0m);
        Assert.Throws<BusinessRuleException>(() => SubscriptionLedger.SetSubscription(db.Connection, customer.Id, MilkType.Cow, double.NaN, Day));
        Assert.Throws<BusinessRuleException>(() => SubscriptionLedger.SetSubscription(db.Connection, customer.Id, MilkType.Cow, double.PositiveInfinity, Day));
        Assert.Throws<BusinessRuleException>(() => SupplierLedger.Add(db.Connection, "Farm", "9811223344", MilkType.Cow, double.NaN, 44m));
    }
}
