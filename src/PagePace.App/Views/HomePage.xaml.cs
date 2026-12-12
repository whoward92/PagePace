using PagePace.App.ViewModels;

namespace PagePace.App.Views;

public sealed partial class HomePage : LoadingPage
{
    public HomePage(HomeViewModel viewModel) : base(viewModel) => InitializeComponent();
}
