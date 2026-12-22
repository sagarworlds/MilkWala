using MilkWala.Models;
using MilkWala.Services.Data;
using Xunit;

namespace MilkWala.Tests;

public class StoreOrderLedgerTests
{
    private static DairyProduct AddPaneer(TestDb db, decimal price = 95m, bool available = true) =>
        db.AddDairyProduct("Malai Paneer", price, available);

    [Fact]
    public void Place_charges_the_wallet_and_creates_the_order_together()
    {
        using var db = new TestDb();
        var customer = db.AddCustomer(200m);
        var paneer = AddPaneer(db);

        StoreOrder order = null!;
        db.InTransaction(c => order = StoreOrderLedger.Place(c, customer.Id, paneer));

        Assert.Equal(105m, db.Connection.Get<Customer>(customer.Id).WalletBalance);
        Assert.Equal(customer.Id, order.CustomerId);
        Assert.Equal(paneer.Id, order.ProductId);
        Assert.Equal(95m, order.TotalPrice);
        Assert.Equal(1, db.Count<StoreOrder>());
        Assert.Equal(1, db.Count<WalletTransaction>());
        // customer update + wallet transaction + order
        Assert.Equal(3, db.Count<SyncQueueItem>());
    }

    [Fact]
    public void Place_with_too_little_balance_writes_nothing()
    {
        using var db = new TestDb();
        var customer = db.AddCustomer(50m);
        var paneer = AddPaneer(db);

        Assert.Throws<InsufficientBalanceException>(
            () => db.InTransaction(c => StoreOrderLedger.Place(c, customer.Id, paneer)));

        Assert.Equal(50m, db.Connection.Get<Customer>(customer.Id).WalletBalance);
        Assert.Equal(0, db.Count<StoreOrder>());
        Assert.Equal(0, db.Count<WalletTransaction>());
        Assert.Equal(0, db.Count<SyncQueueItem>());
    }

    [Fact]
    public void Two_orders_cannot_spend_the_same_money_twice()
    {
        using var db = new TestDb();
        var customer = db.AddCustomer(100m);
        var paneer = AddPaneer(db);

        db.InTransaction(c => StoreOrderLedger.Place(c, customer.Id, paneer));
        // The second order sees the balance left by the first (5), not a stale 100.
        Assert.Throws<InsufficientBalanceException>(
            () => db.InTransaction(c => StoreOrderLedger.Place(c, customer.Id, paneer)));

        Assert.Equal(5m, db.Connection.Get<Customer>(customer.Id).WalletBalance);
        Assert.Equal(1, db.Count<StoreOrder>());
    }

    [Fact]
    public void Place_uses_current_database_price_and_rejects_unavailable_or_missing_products()
    {
        using var db = new TestDb();
        var customer = db.AddCustomer(200m);
        var paneer = AddPaneer(db, price: 95m, available: true);
        var stale = new DairyProduct { Id = paneer.Id, Name = "Stale Paneer", Price = 1m, IsAvailable = true };

        paneer.Price = 120m;
        db.Connection.Update(paneer);
        StoreOrder order = null!;
        db.InTransaction(c => order = StoreOrderLedger.Place(c, customer.Id, stale));
        Assert.Equal(120m, order.TotalPrice);
        Assert.Equal("Malai Paneer", order.ProductName);
        Assert.Equal(80m, db.Reload(customer).WalletBalance);

        paneer.IsAvailable = false;
        db.Connection.Update(paneer);
        Assert.Throws<BusinessRuleException>(
            () => db.InTransaction(c => StoreOrderLedger.Place(c, customer.Id, stale)));

        Assert.Throws<RecordNotFoundException>(
            () => StoreOrderLedger.Place(db.Connection, customer.Id, new DairyProduct { Id = 999, Name = "Ghost", Price = 10m }));
    }

    [Fact]
    public void Place_rejects_a_missing_product()
    {
        using var db = new TestDb();
        var customer = db.AddCustomer(100m);
        Assert.Throws<ArgumentNullException>(() => StoreOrderLedger.Place(db.Connection, customer.Id, null!));
    }
}
