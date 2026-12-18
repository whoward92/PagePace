using LastPageBy.App.ViewModels;

namespace LastPageBy.App.Views;

public sealed partial class SessionPage : LoadingPage
{
    public SessionPage(SessionViewModel viewModel) : base(viewModel) => InitializeComponent();
}
