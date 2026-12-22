using System;
using System.ComponentModel;
using System.Windows;
using CoffeeLoyalty.WPF.ViewModels;

namespace CoffeeLoyalty.WPF.Views;

public partial class LoginWindow : Window
{
    private readonly LoginViewModel _viewModel;
    private bool _syncingPassword;
    private bool _closeRequested;
    private bool _closed;

    public LoginWindow(LoginViewModel viewModel)
    {
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        InitializeComponent();
        DataContext = _viewModel;

        ManagerPasswordBox.PasswordChanged += OnPasswordChanged;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _viewModel.SignInSucceeded += OnSignInSucceeded;
        SyncMaskedPassword();
    }

    // PasswordBox.Password is not a dependency property, so bridge it to the ViewModel.
    private void OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (_syncingPassword)
        {
            return;
        }

        _viewModel.Password = ManagerPasswordBox.Password;
        SyncMaskedPassword();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(LoginViewModel.Password))
        {
            SyncMaskedPassword();
        }

        if (_closeRequested && !_viewModel.IsBusy &&
            (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(LoginViewModel.IsBusy)))
        {
            // Complete the deferred close after the authentication continuation has finished.
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!_closed)
                {
                    Close();
                }
            }));
        }
    }

    private void SyncMaskedPassword()
    {
        if (ManagerPasswordBox.Password == _viewModel.Password)
        {
            return;
        }

        _syncingPassword = true;
        try
        {
            ManagerPasswordBox.Password = _viewModel.Password;
        }
        finally
        {
            _syncingPassword = false;
        }
    }

    // App opens this window modally and owns the transition to MainWindow.
    private void OnSignInSucceeded(object? sender, EventArgs e)
    {
        if (!_closeRequested && !_closed)
        {
            DialogResult = true;
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || !_viewModel.IsBusy)
        {
            return;
        }

        // Request cancellation and keep the window alive until the operation ends.
        e.Cancel = true;
        if (!_closeRequested)
        {
            _closeRequested = true;
            _viewModel.CancelSignIn();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        ManagerPasswordBox.PasswordChanged -= OnPasswordChanged;
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel.SignInSucceeded -= OnSignInSucceeded;

        // The ViewModel is transient; also clear both UI input controls on close.
        _viewModel.SelectedRole = null;
        ManagerPasswordBox.Clear();
        VisiblePasswordBox.Clear();
        DataContext = null;

        base.OnClosed(e);
    }
}
