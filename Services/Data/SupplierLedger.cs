using MilkWala.Localization;
using MilkWala.Helpers;
using MilkWala.Models;
using SQLite;

namespace MilkWala.Services.Data
{
    /// <summary>Farmer onboarding and payouts. Run inside a transaction.</summary>
    public static class SupplierLedger
    {
        /// <summary>Result of a payout.</summary>
        /// <param name="Supplier">The farmer after the payment.</param>
        /// <param name="PurchasesSettled">How many purchases are now fully paid because of this payment.</param>
        /// <param name="Payment">The history entry recorded for this payment.</param>
        public sealed record PayoutResult(FarmerSupplier Supplier, int PurchasesSettled, SupplierPayment Payment);

        /// <summary>Registers a farmer.</summary>
        /// <exception cref="BusinessRuleException">A required field is missing/invalid or the mobile is already registered.</exception>
        public static FarmerSupplier Add(
            SQLiteConnection connection,
            string name,
            string mobile,
            MilkType milkType,
            double defaultFatPercent,
            decimal defaultRatePerLitre)
        {
            name = (name ?? string.Empty).Trim();
            if (name.Length == 0)
                throw new BusinessRuleException(Strings.ErrEnterFarmerName);

            var normalizedMobile = MobileNumber.Normalize(mobile);
            if (normalizedMobile.Length == 0)
                throw new BusinessRuleException(Strings.ErrEnterValidMobile);
            if (!double.IsFinite(defaultFatPercent) || defaultFatPercent <= 0 || defaultFatPercent > 15)
                throw new BusinessRuleException(Strings.ErrFatRange);
            if (defaultRatePerLitre <= 0)
                throw new BusinessRuleException(Strings.ErrRatePositive);

            var duplicate = connection.Table<FarmerSupplier>().ToList()
                .FirstOrDefault(s => MobileNumber.Normalize(s.Mobile) == normalizedMobile);
            if (duplicate != null)
                throw new BusinessRuleException(string.Format(Strings.FmtErrMobileRegisteredTo, duplicate.Name));

            var supplier = new FarmerSupplier
            {
                Name = name,
                Mobile = normalizedMobile,
                MilkType = milkType,
                DefaultFatPercent = defaultFatPercent,
                DefaultRatePerLitre = defaultRatePerLitre
            };
            connection.Insert(supplier);
            SyncQueueWriter.Enqueue(connection, supplier, SyncOperation.Insert);
            return supplier;
        }

        /// <summary>
        /// Pays the farmer: lowers the outstanding payout and marks purchases as paid, oldest first
        /// (a purchase is only "Paid" once its full amount is covered).
        /// </summary>
        /// <exception cref="RecordNotFoundException">The farmer does not exist.</exception>
        /// <exception cref="BusinessRuleException">The amount is not positive or exceeds what is owed.</exception>
        public static PayoutResult Pay(SQLiteConnection connection, int supplierId, decimal amount, DateTime? paidAt = null)
        {
            if (amount <= 0)
                throw new BusinessRuleException(Strings.ErrPaymentPositive);

            var supplier = connection.Find<FarmerSupplier>(supplierId)
                ?? throw new RecordNotFoundException(nameof(FarmerSupplier), supplierId);

            if (amount > supplier.OutstandingPayout)
                throw new BusinessRuleException(string.Format(Strings.FmtErrOnlyOwed, supplier.OutstandingPayout, supplier.Name));

            decimal remaining = amount;
            int settled = 0;
            var unpaid = connection.Table<MilkProcurement>()
                .Where(p => p.SupplierId == supplierId && p.IsPaid == false)
                .ToList()
                .OrderBy(p => p.Date)
                .ThenBy(p => p.Id);

            foreach (var purchase in unpaid)
            {
                if (remaining <= 0)
                    break;

                decimal owed = purchase.TotalAmount - purchase.AmountPaid;
                if (owed <= 0)
                {
                    purchase.IsPaid = true;
                    settled++;
                    connection.Update(purchase);
                    SyncQueueWriter.Enqueue(connection, purchase, SyncOperation.Update);
                    continue;
                }

                decimal applied = Math.Min(owed, remaining);
                purchase.AmountPaid += applied;
                purchase.IsPaid = purchase.AmountPaid >= purchase.TotalAmount;
                remaining -= applied;
                if (purchase.IsPaid)
                    settled++;

                connection.Update(purchase);
                SyncQueueWriter.Enqueue(connection, purchase, SyncOperation.Update);
            }

            // Any amount left over belongs to an opening balance that has no purchase record; it still reduces the debt.
            supplier.OutstandingPayout -= amount;
            connection.Update(supplier);
            SyncQueueWriter.Enqueue(connection, supplier, SyncOperation.Update);

            var payment = new SupplierPayment
            {
                SupplierId = supplier.Id,
                SupplierName = supplier.Name,
                Amount = amount,
                PurchasesSettled = settled,
                Date = paidAt ?? DateTime.Now
            };
            connection.Insert(payment);
            SyncQueueWriter.Enqueue(connection, payment, SyncOperation.Insert);

            return new PayoutResult(supplier, settled, payment);
        }
    }
}
