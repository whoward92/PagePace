using LastPageBy.App.ViewModels;

namespace LastPageBy.App.Views;

public sealed partial class HomePage : LoadingPage
{
    public HomePage(HomeViewModel viewModel) : base(viewModel) => InitializeComponent();
}
