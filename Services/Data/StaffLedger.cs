using MilkWala.Localization;
using MilkWala.Helpers;
using MilkWala.Models;
using SQLite;

namespace MilkWala.Services.Data
{
    /// <summary>Delivery staff accounts. Run inside a transaction.</summary>
    public static class StaffLedger
    {
        /// <summary>
        /// Creates a delivery-staff account. The person signs in with this mobile number and the delivery role.
        /// </summary>
        /// <exception cref="BusinessRuleException">The name or mobile is invalid, or another delivery person already has that number.</exception>
        public static User AddDeliveryStaff(SQLiteConnection connection, string name, string mobile)
        {
            name = (name ?? string.Empty).Trim();
            if (name.Length == 0)
                throw new BusinessRuleException(Strings.ErrEnterStaffName);

            var normalized = MobileNumber.Normalize(mobile);
            if (normalized.Length == 0)
                throw new BusinessRuleException(Strings.ErrEnterValidMobile);

            // Sign-in is by number AND role, so the same number may also be a customer; two staff may not share one.
            var duplicate = connection.Table<User>().ToList()
                .FirstOrDefault(u => u.Role == UserRole.DeliveryBoy && MobileNumber.Normalize(u.MobileNumber) == normalized);
            if (duplicate != null)
                throw new BusinessRuleException(string.Format(Strings.FmtErrMobileBelongsToStaff, duplicate.Name));

            var user = new User { Name = name, MobileNumber = normalized, Role = UserRole.DeliveryBoy, IsActive = true };
            connection.Insert(user);
            SyncQueueWriter.Enqueue(connection, user, SyncOperation.Insert);
            return user;
        }

        /// <summary>
        /// Deactivates a delivery person or brings them back. An inactive account is shown no deliveries and cannot
        /// mark any; the demo login itself still accepts the number. A person who still runs routes cannot be
        /// deactivated: their deliveries would belong to nobody who can deliver them.
        /// </summary>
        /// <exception cref="RecordNotFoundException">The account does not exist.</exception>
        /// <exception cref="BusinessRuleException">The account is not delivery staff, or still runs routes.</exception>
        public static User SetActive(SQLiteConnection connection, int userId, bool active)
        {
            var user = connection.Find<User>(userId)
                ?? throw new RecordNotFoundException(nameof(User), userId);
            if (user.Role != UserRole.DeliveryBoy)
                throw new BusinessRuleException(string.Format(Strings.FmtErrNotStaffAccount, user.Name));

            if (user.IsActive == active)
                return user; // nothing to change, nothing to sync

            if (!active)
            {
                int routes = connection.Table<DeliveryRoute>().Where(r => r.AssignedDeliveryBoyId == userId).Count();
                if (routes > 0)
                    throw new BusinessRuleException(string.Format(Strings.FmtErrStaffHasRoutes, user.Name, routes));
            }

            user.IsActive = active;
            connection.Update(user);
            SyncQueueWriter.Enqueue(connection, user, SyncOperation.Update);
            return user;
        }
    }
}
