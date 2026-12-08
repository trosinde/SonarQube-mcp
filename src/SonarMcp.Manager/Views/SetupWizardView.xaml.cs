using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using SonarMcp.Manager.Core.ViewModels;

namespace SonarMcp.Manager.Views;

public partial class SetupWizardView : UserControl
{
    private SetupWizardViewModel? _vm;

    public SetupWizardView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_vm is not null)
        {
            _vm.PropertyChanged -= OnViewModelChanged;
        }

        _vm = DataContext as SetupWizardViewModel;
        if (_vm is not null)
        {
            _vm.PropertyChanged += OnViewModelChanged;
        }

        TokenBox.Clear();
    }

    // The token goes from the PasswordBox straight into the view model, never through a binding;
    // the box is cleared once the view model has stored and dropped it.
    private void OnTokenChanged(object sender, RoutedEventArgs e)
    {
        if (_vm is not null && _vm.Token != TokenBox.Password)
        {
            _vm.Token = TokenBox.Password;
        }
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_vm is not null && _vm.Token.Length == 0 && TokenBox.Password.Length > 0
            && (e.PropertyName is null or "" or nameof(SetupWizardViewModel.Token) or nameof(SetupWizardViewModel.Step)))
        {
            TokenBox.Clear();
        }
    }
}
