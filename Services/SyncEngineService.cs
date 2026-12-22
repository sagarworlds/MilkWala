using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MilkWala.Models;
using Microsoft.Maui.Networking;

namespace MilkWala.Services
{
    public class SyncEngineService
    {
        private readonly LocalDbService _dbService;
        private readonly SemaphoreSlim _syncGate = new(1, 1);
        private readonly object _listenersLock = new();
        private readonly List<WeakReference<EventHandler>> _listeners = new();
        private volatile bool _isOnline = true;
        private volatile bool _isSyncing;
        private int _pendingSyncCount;
        private DateTime? _lastSyncTime;

        /// <summary>
        /// Weak-referenced event so transient ViewModels rebuilt on navigation or language switches are never
        /// kept alive by this singleton service.
        /// </summary>
        public event EventHandler? SyncStatusChanged
        {
            add
            {
                if (value == null) return;
                lock (_listenersLock)
                {
                    _listeners.Add(new WeakReference<EventHandler>(value));
                }
            }
            remove
            {
                if (value == null) return;
                lock (_listenersLock)
                {
                    _listeners.RemoveAll(wr => !wr.TryGetTarget(out var target) || target == value);
                }
            }
        }

        public bool IsOnline
        {
            get => _isOnline;
            set
            {
                if (_isOnline != value)
                {
                    _isOnline = value;
                    OnSyncStatusChanged();
                    if (_isOnline)
                    {
                        _ = TriggerSyncSafeAsync();
                    }
                }
            }
        }

        public bool IsSyncing
        {
            get => _isSyncing;
            private set
            {
                if (_isSyncing != value)
                {
                    _isSyncing = value;
                    OnSyncStatusChanged();
                }
            }
        }

        public int PendingSyncCount
        {
            get => Volatile.Read(ref _pendingSyncCount);
            private set
            {
                if (Interlocked.Exchange(ref _pendingSyncCount, value) != value)
                {
                    OnSyncStatusChanged();
                }
            }
        }

        public DateTime? LastSyncTime => _lastSyncTime;

        public SyncEngineService(LocalDbService dbService)
        {
            _dbService = dbService;
            _dbService.SyncQueueChanged += OnSyncQueueChanged;
            Connectivity.Current.ConnectivityChanged += OnConnectivityChanged;
            _isOnline = Connectivity.Current.NetworkAccess == NetworkAccess.Internet;
            _ = RefreshPendingCountSafeAsync();
        }

        private void OnSyncQueueChanged(object? sender, EventArgs e)
        {
            _ = RefreshPendingCountSafeAsync();
        }

        private void OnConnectivityChanged(object? sender, ConnectivityChangedEventArgs e)
        {
            IsOnline = e.NetworkAccess == NetworkAccess.Internet;
        }

        private async Task RefreshPendingCountSafeAsync()
        {
            try
            {
                await RefreshPendingCountAsync();
            }
            catch (Exception)
            {
                // Best-effort refresh for fire-and-forget callers (e.g., startup before first DB open).
            }
        }

        private async Task TriggerSyncSafeAsync()
        {
            try
            {
                await TriggerSyncAsync();
            }
            catch (Exception)
            {
                // Handled/logged inside TriggerSyncAsync; prevent unobserved task exceptions on reconnect.
            }
        }

        public async Task RefreshPendingCountAsync()
        {
            var queue = await _dbService.GetPendingSyncItemsAsync();
            PendingSyncCount = queue.Count;
        }

        public async Task TriggerSyncAsync()
        {
            if (!IsOnline)
            {
                await RefreshPendingCountSafeAsync();
                return;
            }

            if (!await _syncGate.WaitAsync(0))
                return;

            int uploadedCount = 0;
            try
            {
                IsSyncing = true;

                var pendingItems = await _dbService.GetPendingSyncItemsAsync();

                foreach (var item in pendingItems)
                {
                    if (!IsOnline)
                        break;

                    // Process each item (Simulate server sync with latency)
                    await Task.Delay(150); // Simulate API latency

                    if (!IsOnline)
                        break;

                    item.Status = SyncStatus.Synced;
                    await _dbService.UpdateAsync(item);
                    uploadedCount++;
                }

                bool completed = IsOnline;
                if (completed)
                    _lastSyncTime = DateTime.UtcNow;

                var log = new SyncLog
                {
                    SyncTime = DateTime.UtcNow,
                    ItemsUploaded = uploadedCount,
                    ItemsDownloaded = completed ? 3 : 0, // Mock server pull
                    Success = completed,
                    LogMessage = completed
                        ? $"Successfully synced {uploadedCount} offline changes to cloud."
                        : $"Sync paused after {uploadedCount} item(s) because connectivity was lost."
                };
                await _dbService.InsertAsync(log);
            }
            catch (Exception ex)
            {
                try
                {
                    var log = new SyncLog
                    {
                        SyncTime = DateTime.UtcNow,
                        ItemsUploaded = uploadedCount,
                        ItemsDownloaded = 0,
                        Success = false,
                        LogMessage = $"Sync failed: {ex.Message}"
                    };
                    await _dbService.InsertAsync(log);
                }
                catch (Exception)
                {
                    // Avoid crashing inside catch when the database itself is unavailable.
                }
            }
            finally
            {
                await RefreshPendingCountSafeAsync();
                IsSyncing = false;
                _syncGate.Release();
            }
        }

        private void OnSyncStatusChanged()
        {
            List<EventHandler> targets;
            lock (_listenersLock)
            {
                targets = new List<EventHandler>(_listeners.Count);
                for (int i = _listeners.Count - 1; i >= 0; i--)
                {
                    if (_listeners[i].TryGetTarget(out var target))
                        targets.Add(target);
                    else
                        _listeners.RemoveAt(i);
                }
            }

            foreach (var target in targets)
                target(this, EventArgs.Empty);
        }
    }
}
