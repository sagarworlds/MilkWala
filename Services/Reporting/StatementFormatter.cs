using System.Globalization;
using MilkWala.Localization;
using MilkWala.Models;

namespace MilkWala.Services.Reporting
{
    /// <summary>Builds the monthly statement text a vendor sends to a customer (for example over WhatsApp).</summary>
    public static class StatementFormatter
    {
        /// <summary>
        /// Statement for the calendar month containing <paramref name="month"/>: one line per billed delivery,
        /// the totals, and what the customer currently holds or owes. The wording follows the app's current language.
        /// Deliveries from other months are ignored, so the period shown always matches the figures. Numbers and dates
        /// use fixed (invariant) formatting so the figures read the same on every device.
        /// </summary>
        public static string Build(Customer customer, IEnumerable<Delivery> deliveries, DateTime month)
        {
            ArgumentNullException.ThrowIfNull(customer);

            var inMonth = deliveries
                .Where(d => d.DeliveryDate.Year == month.Year && d.DeliveryDate.Month == month.Month)
                .OrderBy(d => d.DeliveryDate)
                .ToList();
            var billed = inMonth.Where(d => DeliveryStats.IsFulfilled(d.Status)).ToList();
            int billedDays = billed.Select(d => d.DeliveryDate.Date).Distinct().Count();
            int notDeliveredDays = inMonth
                .Where(d => d.Status is DeliveryStatus.Skipped or DeliveryStatus.Holiday or DeliveryStatus.Missed)
                .Select(d => d.DeliveryDate.Date)
                .Distinct()
                .Count();

            static string Fmt(string format, params object[] args) => string.Format(CultureInfo.InvariantCulture, format, args);

            var lines = new List<string>
            {
                Strings.StmtTitle,
                Fmt(Strings.FmtStmtCustomer, customer.Name),
                Fmt(Strings.FmtStmtMobile, customer.Mobile),
                Fmt(Strings.FmtStmtPeriod, month),
                "--------------------------------"
            };

            foreach (var d in billed)
                lines.Add(Fmt(Strings.FmtStmtLine, d.DeliveryDate, d.QuantityLitres, EnumText.For(d.MilkType), d.TotalPrice));
            if (billed.Count == 0)
                lines.Add(Strings.StmtNoDeliveries);

            lines.Add("--------------------------------");
            lines.Add(Fmt(Strings.FmtStmtDaysDelivered, billedDays));
            if (notDeliveredDays > 0)
                lines.Add(Fmt(Strings.FmtStmtDaysSkipped, notDeliveredDays));
            lines.Add(Fmt(Strings.FmtStmtTotalLitres, DeliveryStats.Litres(inMonth)));
            lines.Add(Fmt(Strings.FmtStmtTotalBill, DeliveryStats.Revenue(inMonth)));
            lines.Add(Fmt(Strings.FmtStmtWallet, customer.WalletBalance));
            lines.Add(Fmt(Strings.FmtStmtDues, customer.OutstandingBalance));
            lines.Add("--------------------------------");
            lines.Add(Strings.StmtThanks);

            return string.Join(Environment.NewLine, lines);
        }
    }
}
