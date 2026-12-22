using MilkWala.Localization;
using MilkWala.Models;
using SQLite;

namespace MilkWala.Services.Data
{
    /// <summary>Places dairy-store orders. Run inside a transaction so payment and order are one unit.</summary>
    public static class StoreOrderLedger
    {
        /// <summary>
        /// Re-reads the product inside the transaction, verifies it is available, charges its current price
        /// to the customer's wallet, and creates the order. If the wallet is too low nothing is written.
        /// </summary>
        /// <exception cref="InsufficientBalanceException">The wallet cannot cover the product price.</exception>
        /// <exception cref="BusinessRuleException">The product is no longer available.</exception>
        /// <exception cref="RecordNotFoundException">The product or customer does not exist.</exception>
        public static StoreOrder Place(SQLiteConnection connection, int customerId, DairyProduct product)
        {
            ArgumentNullException.ThrowIfNull(product);

            var stored = connection.Find<DairyProduct>(product.Id)
                ?? throw new RecordNotFoundException(nameof(DairyProduct), product.Id);
            if (!stored.IsAvailable)
                throw new BusinessRuleException(Strings.ErrProductUnavailable);

            WalletLedger.Debit(connection, customerId, stored.Price, $"Purchased {stored.Name} from Store");

            var order = new StoreOrder
            {
                CustomerId = customerId,
                ProductId = stored.Id,
                ProductName = stored.Name,
                Quantity = 1,
                TotalPrice = stored.Price,
                OrderDate = DateTime.Now,
                Status = "Scheduled with tomorrow's milk"
            };
            connection.Insert(order);
            SyncQueueWriter.Enqueue(connection, order, SyncOperation.Insert);

            return order;
        }
    }
}
