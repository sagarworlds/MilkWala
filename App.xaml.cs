using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using MilkWala.Services;
using MilkWala.Views;

namespace MilkWala
{
    public partial class App : Application
    {
        private readonly IServiceProvider _services;

        public App(LocalizationService localization, IServiceProvider services)
        {
            InitializeComponent();
            _services = services;

            // Text is read when a screen loads, so a language change rebuilds the visible screens.
            localization.LanguageChanged += OnLanguageChanged;
        }

        protected override Window CreateWindow(IActivationState? activationState)
        {
            return new Window(_services.GetRequiredService<AuthPage>());
        }

        private void OnLanguageChanged(object? sender, EventArgs e)
        {
            MainThread.BeginInvokeOnMainThread(() =>
            {
                var window = Windows.FirstOrDefault();
                if (window == null)
                    return;

                // Signed in with a valid role: rebuild the role's shell. Otherwise show a fresh login page.
                window.Page = window.Page is Shell && AppShell.TryResolveActiveRole(out _)
                    ? new AppShell()
                    : _services.GetRequiredService<AuthPage>();
            });
        }
    }
}
