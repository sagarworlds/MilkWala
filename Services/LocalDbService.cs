using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SQLite;
using Microsoft.Extensions.Logging;
using Microsoft.Maui.Storage;
using MilkWala.Helpers;
using MilkWala.Models;
using MilkWala.Services.Data;

namespace MilkWala.Services
{
    public class LocalDbService
    {
        private readonly SemaphoreSlim _dbGate = new(1, 1);
        private volatile SQLiteAsyncConnection? _db;
        private readonly string _dbPath;
        private readonly ILogger<LocalDbService> _logger;
        private volatile SingleFlightInitializer _initializer;

        /// <summary>Raised after a transactional write or database restore completes, so pending sync counts stay fresh.</summary>
        public event EventHandler? SyncQueueChanged;

        public LocalDbService(ILogger<LocalDbService> logger)
        {
            _logger = logger;
            _dbPath = Path.Combine(FileSystem.AppDataDirectory, "MilkWala_v1.db");
            _initializer = new SingleFlightInitializer(InitializeCoreAsync);
        }

        /// <summary>Folder where backups are written.</summary>
        public string BackupFolder => Path.Combine(FileSystem.AppDataDirectory, "Backups");

        /// <summary>
        /// Replaces the live database with the file at <paramref name="sourcePath"/> (a validated backup): stages and
        /// validates the copy first, acquires the database gate so no query or sync overlaps, swaps the file safely
        /// (restoring the previous file if the move fails), then reopens and migrates it.
        /// </summary>
        /// <exception cref="IOException">The file could not be copied; the previous database stays in place.</exception>
        public async Task ReplaceDatabaseFileAsync(string sourcePath)
        {
            var staged = _dbPath + ".restoring";
            var previous = _dbPath + ".previous";

            // Stage and validate before touching the live connection or side files.
            File.Copy(sourcePath, staged, overwrite: true);
            SqliteBackup.Validate(staged);

            await _dbGate.WaitAsync();
            Exception? replaceError = null;
            bool movedPrevious = false;
            try
            {
                var old = _db;
                _db = null;
                if (old != null)
                    await old.CloseAsync();

                // Save the old file until the swap succeeds so a failed move leaves the previous database intact.
                if (File.Exists(_dbPath))
                {
                    File.Move(_dbPath, previous, overwrite: true);
                    movedPrevious = true;
                }

                // Stale side files from the old database would be applied to the restored one.
                foreach (var suffix in new[] { "-journal", "-wal", "-shm" })
                {
                    var side = _dbPath + suffix;
                    if (File.Exists(side))
                        File.Delete(side);
                }

                File.Move(staged, _dbPath, overwrite: true);
                if (movedPrevious && File.Exists(previous))
                    File.Delete(previous);
            }
            catch (Exception ex)
            {
                replaceError = ex;
                _logger.LogError(ex, "Restoring the database from {BackupPath} failed", sourcePath);

                if (movedPrevious && File.Exists(previous) && !File.Exists(_dbPath))
                {
                    try
                    {
                        File.Move(previous, _dbPath, overwrite: true);
                    }
                    catch (Exception rollbackEx)
                    {
                        _logger.LogError(rollbackEx, "Failed to restore previous database file after failed restore");
                    }
                }

                throw;
            }
            finally
            {
                try
                {
                    if (File.Exists(staged))
                        File.Delete(staged);
                }
                catch (Exception cleanupEx)
                {
                    _logger.LogWarning(cleanupEx, "Could not clean up staged restore file {StagedPath}", staged);
                }

                // Reopen directly while holding _dbGate (calling InitAsync here would re-enter _dbGate if locked).
                _initializer = new SingleFlightInitializer(InitializeCoreAsync);
                try
                {
                    await InitializeCoreAsync();
                }
                catch (Exception reopenEx)
                {
                    _logger.LogError(reopenEx, "Failed to reopen database after restore attempt");
                    if (replaceError == null)
                        throw;
                }
                finally
                {
                    _dbGate.Release();
                }
            }

            RaiseSyncQueueChanged();
        }

        /// <summary>
        /// Opens the database and creates missing tables. Safe to call from many places at once:
        /// all callers share one initialisation, so we never open two connections or create tables twice.
        /// </summary>
        /// <exception cref="Exception">Rethrows the underlying SQLite/IO error after logging it; a later call retries.</exception>
        public Task InitAsync() => _initializer.EnsureAsync();

        private async Task InitializeCoreAsync()
        {
            var db = new SQLiteAsyncConnection(_dbPath, SQLiteOpenFlags.Create | SQLiteOpenFlags.ReadWrite | SQLiteOpenFlags.SharedCache);

            try
            {
                await db.CreateTableAsync<User>();
                await db.CreateTableAsync<LoginSession>();
                await db.CreateTableAsync<Customer>();
                await db.CreateTableAsync<Vendor>();
                await db.CreateTableAsync<DeliveryRoute>();
                await db.CreateTableAsync<Product>();
                await db.CreateTableAsync<Delivery>();
                await db.CreateTableAsync<Subscription>();
                await db.CreateTableAsync<Payment>();
                await db.CreateTableAsync<WalletTransaction>();
                await db.CreateTableAsync<Expense>();
                await db.CreateTableAsync<Complaint>();
                await db.CreateTableAsync<SpecialOrder>();
                await db.CreateTableAsync<FarmerSupplier>();
                await db.CreateTableAsync<MilkProcurement>();
                await db.CreateTableAsync<SupplierPayment>();
                await db.CreateTableAsync<DairyProduct>();
                await db.CreateTableAsync<StoreOrder>();
                await db.CreateTableAsync<SyncQueueItem>();
                await db.CreateTableAsync<SyncLog>();

                // Publish the connection only once every table exists, so Database never exposes a half-built schema.
                _db = db;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to initialise local database at {DatabasePath}", _dbPath);
                await db.CloseAsync();
                throw;
            }
        }

        public SQLiteAsyncConnection Database
        {
            get
            {
                var db = _db;
                if (db == null)
                    throw new InvalidOperationException("Database has not been initialized. Call InitAsync first.");
                return db;
            }
        }

        private async Task<T> WithDbAsync<T>(Func<SQLiteAsyncConnection, Task<T>> work)
        {
            await _dbGate.WaitAsync();
            try
            {
                await InitAsync();
                return await work(Database);
            }
            finally
            {
                _dbGate.Release();
            }
        }

        private Task WithDbAsync(Func<SQLiteAsyncConnection, Task> work) =>
            WithDbAsync(async db =>
            {
                await work(db);
                return 0;
            });

        /// <summary>Executes a consistent SQLite snapshot (VACUUM INTO) while holding the database gate.</summary>
        public Task ExecuteSnapshotAsync(string destinationPath) =>
            WithDbAsync(db => db.ExecuteAsync(SqliteBackup.SnapshotSql, destinationPath));

        /// <summary>Returns all pending sync queue items under the database gate.</summary>
        public Task<List<SyncQueueItem>> GetPendingSyncItemsAsync() =>
            WithDbAsync(db => db.Table<SyncQueueItem>().Where(q => q.Status == SyncStatus.Pending).ToListAsync());

        #region Generic CRUD Operations
        public Task<List<T>> GetAllAsync<T>() where T : new() =>
            WithDbAsync(db => db.Table<T>().ToListAsync());

        public Task<T?> GetByIdAsync<T>(int id) where T : new() =>
            WithDbAsync(async db => (T?)await db.FindAsync<T>(id));

        public Task<int> InsertAsync<T>(T item) where T : new() =>
            WithDbAsync(db => db.InsertAsync(item));

        public Task<int> UpdateAsync<T>(T item) where T : new() =>
            WithDbAsync(db => db.UpdateAsync(item));

        public Task<int> DeleteAsync<T>(T item) where T : new() =>
            WithDbAsync(db => db.DeleteAsync(item));
        #endregion

        #region Query Helpers
        public Task<Customer?> GetCustomerByUserIdAsync(int userId) =>
            WithDbAsync(async db => (Customer?)await db.Table<Customer>().FirstOrDefaultAsync(c => c.UserId == userId));

        public Task<List<Delivery>> GetCustomerDeliveriesAsync(int customerId, DateTime? monthYear = null) =>
            WithDbAsync(db =>
            {
                if (monthYear.HasValue)
                {
                    var start = new DateTime(monthYear.Value.Year, monthYear.Value.Month, 1);
                    var end = start.AddMonths(1);
                    return db.Table<Delivery>()
                        .Where(d => d.CustomerId == customerId && d.DeliveryDate >= start && d.DeliveryDate < end)
                        .OrderBy(d => d.DeliveryDate)
                        .ToListAsync();
                }

                return db.Table<Delivery>()
                    .Where(d => d.CustomerId == customerId)
                    .OrderByDescending(d => d.DeliveryDate)
                    .ToListAsync();
            });

        /// <summary>
        /// Deliveries dated within [<paramref name="startInclusive"/>, <paramref name="endExclusive"/>), filtered in SQL
        /// (DeliveryDate is indexed) instead of loading the whole table.
        /// </summary>
        public Task<List<Delivery>> GetDeliveriesBetweenAsync(DateTime startInclusive, DateTime endExclusive) =>
            WithDbAsync(db => db.Table<Delivery>()
                .Where(d => d.DeliveryDate >= startInclusive && d.DeliveryDate < endExclusive)
                .OrderBy(d => d.DeliveryDate)
                .ToListAsync());

        public Task<List<Delivery>> GetTodayDeliveriesAsync(DateTime date)
        {
            var start = date.Date;
            return GetDeliveriesBetweenAsync(start, start.AddDays(1));
        }

        /// <summary>
        /// Runs <paramref name="work"/> in one SQLite transaction. If it throws, every write it made is rolled back
        /// and the exception is rethrown.
        /// </summary>
        public async Task RunInTransactionAsync(Action<SQLiteConnection> work)
        {
            ArgumentNullException.ThrowIfNull(work);
            await WithDbAsync(db => db.RunInTransactionAsync(work));
            RaiseSyncQueueChanged();
        }

        /// <summary>Inserts the entity and queues it for sync, atomically. The entity's Id is populated on return.</summary>
        public Task InsertWithSyncAsync(object item) =>
            RunInTransactionAsync(connection =>
            {
                connection.Insert(item);
                SyncQueueWriter.Enqueue(connection, item, SyncOperation.Insert);
            });

        /// <summary>Updates the entity and queues the change for sync, atomically (skipping enqueue if no row matched).</summary>
        public Task UpdateWithSyncAsync(object item) =>
            RunInTransactionAsync(connection =>
            {
                if (connection.Update(item) > 0)
                    SyncQueueWriter.Enqueue(connection, item, SyncOperation.Update);
            });

        private void RaiseSyncQueueChanged() => SyncQueueChanged?.Invoke(this, EventArgs.Empty);
        #endregion
    }
}
