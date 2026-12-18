using LastPageBy.App.ViewModels;

namespace LastPageBy.App.Views;

public sealed partial class TimerPage : LoadingPage
{
    public TimerPage(TimerViewModel viewModel) : base(viewModel) => InitializeComponent();
}
