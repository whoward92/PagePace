using PagePace.App.ViewModels;

namespace PagePace.App.Views;

public sealed partial class SessionPage : LoadingPage
{
    public SessionPage(SessionViewModel viewModel) : base(viewModel) => InitializeComponent();
}
