using PagePace.App.ViewModels;

namespace PagePace.App.Views;

public sealed partial class LibraryPage : LoadingPage
{
    public LibraryPage(LibraryViewModel viewModel) : base(viewModel) => InitializeComponent();
}
