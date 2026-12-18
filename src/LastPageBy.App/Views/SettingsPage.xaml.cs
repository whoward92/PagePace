using LastPageBy.App.ViewModels;

namespace LastPageBy.App.Views;

public sealed partial class SettingsPage : LoadingPage
{
    public SettingsPage(SettingsViewModel viewModel) : base(viewModel) => InitializeComponent();
}
