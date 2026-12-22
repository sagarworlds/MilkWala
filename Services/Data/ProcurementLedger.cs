using MilkWala.Localization;
using MilkWala.Models;
using SQLite;

namespace MilkWala.Services.Data
{
    /// <summary>Records milk bought from a farmer and the payout owed for it, as one unit of work.</summary>
    public static class ProcurementLedger
    {
        private const double MaxLitres = 1_000_000;

        /// <summary>
        /// Inserts the purchase and adds its value to the supplier's outstanding payout.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="litres"/> is not a finite positive number within range.</exception>
        /// <exception cref="BusinessRuleException">Fat %, SNF %, or rate per litre is out of range.</exception>
        /// <exception cref="RecordNotFoundException">The supplier does not exist.</exception>
        public static MilkProcurement Record(
            SQLiteConnection connection,
            int supplierId,
            double litres,
            double fatPercent,
            double snfPercent,
            decimal ratePerLitre,
            DateTime recordedAt)
        {
            if (!double.IsFinite(litres) || litres <= 0 || litres > MaxLitres)
                throw new ArgumentOutOfRangeException(nameof(litres), litres, "Litres must be greater than zero.");
            if (!double.IsFinite(fatPercent) || fatPercent <= 0 || fatPercent > 15)
                throw new BusinessRuleException(Strings.ErrFatRange);
            if (!double.IsFinite(snfPercent) || snfPercent < 0 || snfPercent > 15)
                throw new BusinessRuleException(Strings.ErrSnfRange);
            if (ratePerLitre <= 0)
                throw new BusinessRuleException(Strings.ErrRatePositive);

            var supplier = connection.Find<FarmerSupplier>(supplierId)
                ?? throw new RecordNotFoundException(nameof(FarmerSupplier), supplierId);

            var procurement = new MilkProcurement
            {
                SupplierId = supplier.Id,
                SupplierName = supplier.Name,
                Date = recordedAt,
                MilkType = supplier.MilkType,
                Litres = litres,
                FatPercent = fatPercent,
                SnfPercent = snfPercent,
                RatePerLitre = ratePerLitre,
                IsPaid = false
            };

            // Compute total before persisting so an invalid/overflowing calculation never inserts a partial row.
            decimal total = procurement.TotalAmount;
            connection.Insert(procurement);
            SyncQueueWriter.Enqueue(connection, procurement, SyncOperation.Insert);

            supplier.OutstandingPayout += total;
            connection.Update(supplier);
            SyncQueueWriter.Enqueue(connection, supplier, SyncOperation.Update);

            return procurement;
        }
    }
}
