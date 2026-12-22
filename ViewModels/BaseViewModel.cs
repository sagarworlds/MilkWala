using System;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Maui.ApplicationModel;
using MilkWala.Helpers;
using MilkWala.Localization;
using MilkWala.Services;

namespace MilkWala.ViewModels
{
    public partial class BaseViewModel : ObservableObject
    {
        protected readonly LocalDbService DbService;
        protected readonly SyncEngineService SyncEngine;
        protected readonly LocalizationService Localization;
        protected readonly ILogger Logger;
        private int _busyCount;

        [ObservableProperty]
        private bool _isBusy;

        [ObservableProperty]
        private string _title = string.Empty;

        [ObservableProperty]
        private bool _isOnline;

        [ObservableProperty]
        private bool _isSyncing;

        [ObservableProperty]
        private int _pendingSyncCount;

        [ObservableProperty]
        private string _syncStatusText = "Online (Synced)";

        /// <summary>Outcome of the last user action ("Delivered to Rahul. ₹93.00 charged to wallet."), shown in the shared header.</summary>
        [ObservableProperty]
        private string _statusMessage = string.Empty;

        /// <summary>Last failure from a guarded command, shown in the shared header banner. Empty when all is well.</summary>
        [ObservableProperty]
        private string _errorMessage = string.Empty;

        public BaseViewModel(
            LocalDbService dbService,
            SyncEngineService syncEngine,
            LocalizationService localization,
            ILoggerFactory loggerFactory)
        {
            DbService = dbService;
            SyncEngine = syncEngine;
            Localization = localization;
            Logger = loggerFactory.CreateLogger(GetType());

            SyncEngine.SyncStatusChanged += OnSyncStatusChanged;
            UpdateSyncState();
        }

        private void OnSyncStatusChanged(object? sender, EventArgs e)
        {
            if (MainThread.IsMainThread)
                UpdateSyncState();
            else
                MainThread.BeginInvokeOnMainThread(UpdateSyncState);
        }

        protected void UpdateSyncState()
        {
            IsOnline = SyncEngine.IsOnline;
            IsSyncing = SyncEngine.IsSyncing;
            PendingSyncCount = SyncEngine.PendingSyncCount;

            if (IsSyncing)
                SyncStatusText = Strings.SyncSyncing;
            else if (!IsOnline)
                SyncStatusText = string.Format(Strings.SyncOffline, PendingSyncCount);
            else if (PendingSyncCount > 0)
                SyncStatusText = string.Format(Strings.SyncOnlinePending, PendingSyncCount);
            else
                SyncStatusText = Strings.SyncOnlineSynced;
        }

        /// <summary>
        /// Runs a command body with busy-state handling and failure reporting: sets <see cref="IsBusy"/> for the
        /// duration, logs any exception with context, and shows a readable message in <see cref="ErrorMessage"/>.
        /// Nested calls (a command invoking another command) leave the outer call in charge of <see cref="IsBusy"/>.
        /// </summary>
        /// <param name="work">The command body.</param>
        /// <param name="operation">Filled in with the calling method's name; used to word the message.</param>
        protected async Task RunSafeAsync(Func<Task> work, [CallerMemberName] string operation = "")
        {
            // Only the outermost command clears the old messages; a command that calls another (e.g. mark delivered
            // then reload the list) must not wipe the message it has just set.
            int active = Interlocked.Increment(ref _busyCount);
            bool ownsBusyState = active == 1;
            if (ownsBusyState)
            {
                ErrorMessage = string.Empty;
                StatusMessage = string.Empty;
                IsBusy = true;
            }

            try
            {
                var outcome = await OperationGuard.RunAsync(
                    work,
                    ex => Logger.LogError(ex, "{Operation} failed in {ViewModel}", operation, GetType().Name),
                    operation);

                if (!outcome.Succeeded)
                    ErrorMessage = outcome.ErrorMessage ?? string.Empty;
            }
            finally
            {
                if (Interlocked.Decrement(ref _busyCount) == 0)
                    IsBusy = false;
            }
        }

        /// <summary>Switches the app language (en / hi / mr) and rebuilds the screens in it.</summary>
        [RelayCommand]
        public void SetLanguage(string code)
        {
            Localization.SetLanguage(code);
        }

        [RelayCommand]
        public async Task ToggleSyncAsync()
        {
            SyncEngine.IsOnline = !SyncEngine.IsOnline;
            await Task.CompletedTask;
        }

        [RelayCommand]
        public async Task ForceSyncNowAsync()
        {
            await RunSafeAsync(SyncEngine.TriggerSyncAsync);
        }
    }
}
