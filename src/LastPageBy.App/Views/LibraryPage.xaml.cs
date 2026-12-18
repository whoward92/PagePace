using LastPageBy.App.ViewModels;

namespace LastPageBy.App.Views;

public sealed partial class LibraryPage : LoadingPage
{
    public LibraryPage(LibraryViewModel viewModel) : base(viewModel) => InitializeComponent();
}
