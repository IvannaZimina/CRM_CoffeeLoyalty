using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using CoffeeLoyalty.Core.Enums;
using CoffeeLoyalty.Core.Interfaces.Services;
using CoffeeLoyalty.Core.resources;
using CoffeeLoyalty.WPF.Commands;

namespace CoffeeLoyalty.WPF.ViewModels;

public sealed class LoginViewModel : ViewModelBase
{
    private readonly IAuthService _authService;
    private UserRole? _selectedRole;
    private string _password = string.Empty;
    private bool _isPasswordVisible;
    private string _errorMessage = string.Empty;
    private bool _isBusy;
    private CancellationTokenSource? _signInCancellation;

    public LoginViewModel(IAuthService authService)
    {
        _authService = authService ?? throw new ArgumentNullException(nameof(authService));

        SignInCommand = new AsyncRelayCommand(
            _ => SignInAsync(),
            _ => CanSignIn(),
            ReportUnexpectedFailure);

        TogglePasswordVisibilityCommand = new RelayCommand(
            _ => TogglePasswordVisibility(),
            _ => CanTogglePasswordVisibility());
    }

    public AsyncRelayCommand SignInCommand { get; }
    public RelayCommand TogglePasswordVisibilityCommand { get; }

    // The view decides which window to open after successful authentication.
    public event EventHandler? SignInSucceeded;

    public UserRole? SelectedRole
    {
        get => _selectedRole;
        set
        {
            if (IsBusy || !SetProperty(ref _selectedRole, value))
            {
                return;
            }

            ClearCredentials();
            ErrorMessage = string.Empty;
            RefreshCommands();
        }
    }

    public string Password
    {
        get => _password;
        set
        {
            if (IsBusy || SelectedRole != UserRole.Manager)
            {
                return;
            }

            if (SetProperty(ref _password, value ?? string.Empty))
            {
                ErrorMessage = string.Empty;
                RefreshCommands();
            }
        }
    }

    public bool IsPasswordVisible
    {
        get => _isPasswordVisible;
        private set => SetProperty(ref _isPasswordVisible, value);
    }

    public string ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (SetProperty(ref _errorMessage, value))
            {
                OnPropertyChanged(nameof(HasError));
            }
        }
    }

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                RefreshCommands();
            }
        }
    }

    private bool CanSignIn()
    {
        return !IsBusy && (SelectedRole == UserRole.Cashier ||
            (SelectedRole == UserRole.Manager && !string.IsNullOrWhiteSpace(Password)));
    }

    private bool CanTogglePasswordVisibility()
    {
        return !IsBusy && SelectedRole == UserRole.Manager;
    }

    private void TogglePasswordVisibility()
    {
        if (CanTogglePasswordVisibility())
        {
            IsPasswordVisible = !IsPasswordVisible;
        }
    }

    private async Task SignInAsync()
    {
        if (!CanSignIn() || SelectedRole is not UserRole role)
        {
            return;
        }

        using var cancellation = new CancellationTokenSource();
        _signInCancellation = cancellation;
        bool succeeded = false;

        ErrorMessage = string.Empty;
        IsBusy = true;

        try
        {
            // Authentication, password verification, session state and auditing belong to Core.
            var result = await _authService.LoginAsync(
                role,
                role == UserRole.Manager ? Password : null,
                cancellation.Token);

            if (cancellation.IsCancellationRequested)
            {
                // A late successful response must not leave the window authenticated after cancellation.
                if (result.IsSuccess)
                {
                    await _authService.LogoutAsync(CancellationToken.None);
                }
            }
            else if (result.IsSuccess)
            {
                succeeded = true;
            }
            else
            {
                // Map known error codes to safe resources rather than displaying arbitrary service details.
                ErrorMessage = result.ErrorCode switch
                {
                    "INVALID_CREDENTIALS" => CoreResources.ErrorAuthInvalidCredentials,
                    "AUTH_UPDATE_FAILED" => CoreResources.ErrorAuthUpdateFailed,
                    _ => CoreResources.ErrorAuthFailed
                };
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            // An intentional cancellation does not navigate or show an authentication error.
        }
        catch (Exception exception)
        {
            ReportUnexpectedFailure(exception);
        }
        finally
        {
            _signInCancellation = null;
            ClearCredentials();
            IsBusy = false;
        }

        if (succeeded)
        {
            SignInSucceeded?.Invoke(this, EventArgs.Empty);
        }
    }

    // Window lifecycle integration can request cancellation without manipulating the session.
    public void CancelSignIn()
    {
        _signInCancellation?.Cancel();
    }

    private void ClearCredentials()
    {
        // Clear the backing field even while the public input setter is blocked.
        SetProperty(ref _password, string.Empty, nameof(Password));
        IsPasswordVisible = false;
    }

    private void RefreshCommands()
    {
        SignInCommand.RaiseCanExecuteChanged();
        TogglePasswordVisibilityCommand.RaiseCanExecuteChanged();
    }

    private void ReportUnexpectedFailure(Exception exception)
    {
        // Never expose or trace an exception message that might contain credentials.
        Trace.TraceError("LoginViewModel sign-in failed: {0}", exception.GetType().Name);
        ErrorMessage = CoreResources.ErrorAuthFailed;
    }
}
