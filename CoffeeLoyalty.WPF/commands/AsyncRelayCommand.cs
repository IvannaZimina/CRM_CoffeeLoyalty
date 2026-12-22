using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows.Input;

namespace CoffeeLoyalty.WPF.Commands;

// Use this command on the WPF UI thread, like the other presentation commands.
public sealed class AsyncRelayCommand : ICommand
{
    private readonly Func<object?, Task> _executeAsync;
    private readonly Func<object?, bool>? _canExecute;
    private readonly Action<Exception>? _onError;
    private bool _isExecuting;

    public AsyncRelayCommand(
        Func<object?, Task> executeAsync,
        Func<object?, bool>? canExecute = null,
        Action<Exception>? onError = null)
    {
        _executeAsync = executeAsync ?? throw new ArgumentNullException(nameof(executeAsync));
        _canExecute = canExecute;
        _onError = onError;
    }

    public bool IsExecuting => _isExecuting;

    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter)
    {
        return !_isExecuting && (_canExecute?.Invoke(parameter) ?? true);
    }

    // ICommand requires a void entry point; the awaitable method performs the work.
    public async void Execute(object? parameter)
    {
        try
        {
            await ExecuteAsync(parameter);
        }
        catch (Exception exception)
        {
            ReportError(exception);
        }
    }

    public async Task ExecuteAsync(object? parameter = null)
    {
        if (!CanExecute(parameter))
        {
            return;
        }

        _isExecuting = true;
        try
        {
            RaiseCanExecuteChanged();
            await _executeAsync(parameter);
        }
        catch (Exception exception)
        {
            ReportError(exception);
        }
        finally
        {
            _isExecuting = false;
            RaiseCanExecuteChanged();
        }
    }

    public void RaiseCanExecuteChanged()
    {
        CanExecuteChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ReportError(Exception exception)
    {
        if (_onError is null)
        {
            // Trace only the exception type, not potentially sensitive exception messages.
            Trace.TraceError("AsyncRelayCommand failed: {0}", exception.GetType().Name);
            return;
        }

        try
        {
            _onError(exception);
        }
        catch (Exception callbackException)
        {
            Trace.TraceError("AsyncRelayCommand error callback failed: {0}", callbackException.GetType().Name);
        }
    }
}
