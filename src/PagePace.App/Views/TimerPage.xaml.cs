using PagePace.App.ViewModels;

namespace PagePace.App.Views;

public sealed partial class TimerPage : LoadingPage
{
    public TimerPage(TimerViewModel viewModel) : base(viewModel) => InitializeComponent();
}
