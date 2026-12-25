using System;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace CoffeeLoyalty.WPF.Helpers;

/// <summary>Reveals a native scrollbar during scrolling or interaction and fades it at rest.</summary>
public static class ScrollBarAutoHide
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(ScrollBarAutoHide),
        new PropertyMetadata(false, OnIsEnabledChanged));

    private static readonly DependencyProperty StateProperty = DependencyProperty.RegisterAttached(
        "State", typeof(ActivityState), typeof(ScrollBarAutoHide));

    public static bool GetIsEnabled(DependencyObject target) => (bool)target.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(DependencyObject target, bool value) =>
        target.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not ScrollBar bar)
            return;

        if (bar.GetValue(StateProperty) is ActivityState previous)
        {
            previous.Dispose();
            bar.ClearValue(StateProperty);
        }

        if ((bool)e.NewValue)
            bar.SetValue(StateProperty, new ActivityState(bar));
    }

    private sealed class ActivityState : IDisposable
    {
        private const double RestOpacity = 0.0;
        private readonly ScrollBar bar;
        private readonly DispatcherTimer timer;

        public ActivityState(ScrollBar bar)
        {
            this.bar = bar;
            timer = new DispatcherTimer(DispatcherPriority.Background, bar.Dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(850)
            };
            timer.Tick += OnIdle;
            bar.Loaded += OnLoaded;
            bar.Unloaded += OnUnloaded;
            bar.ValueChanged += OnValueChanged;
            bar.MouseEnter += OnMouseEnter;
            bar.MouseLeave += OnMouseLeave;
            bar.IsMouseCaptureWithinChanged += OnInteractionChanged;
            bar.IsKeyboardFocusWithinChanged += OnInteractionChanged;
            if (bar.IsLoaded)
                Reset();
        }

        private bool IsInteracting =>
            bar.IsMouseOver || bar.IsMouseCaptureWithin || bar.IsKeyboardFocusWithin;

        private void OnLoaded(object sender, RoutedEventArgs e) => Reset();

        private void Reset()
        {
            timer.Stop();
            SetOpacity(IsInteracting ? 1 : RestOpacity, 0);
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            timer.Stop();
            bar.BeginAnimation(UIElement.OpacityProperty, null);
        }

        private void OnValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e) => Reveal();
        private void OnMouseEnter(object sender, MouseEventArgs e) => Reveal();
        private void OnMouseLeave(object sender, MouseEventArgs e) => Reveal();
        private void OnInteractionChanged(object sender, DependencyPropertyChangedEventArgs e) => Reveal();

        private void Reveal()
        {
            if (!bar.IsLoaded || !bar.IsVisible)
                return;

            timer.Stop();
            SetOpacity(1, 0);
            if (!IsInteracting)
                timer.Start();
        }

        private void OnIdle(object? sender, EventArgs e)
        {
            timer.Stop();
            if (bar.IsLoaded && !IsInteracting)
                SetOpacity(RestOpacity, 180);
        }

        private void SetOpacity(double opacity, int durationMs)
        {
            bar.BeginAnimation(UIElement.OpacityProperty,
                new DoubleAnimation(opacity, new Duration(TimeSpan.FromMilliseconds(durationMs))),
                HandoffBehavior.SnapshotAndReplace);
        }

        public void Dispose()
        {
            timer.Stop();
            timer.Tick -= OnIdle;
            bar.Loaded -= OnLoaded;
            bar.Unloaded -= OnUnloaded;
            bar.ValueChanged -= OnValueChanged;
            bar.MouseEnter -= OnMouseEnter;
            bar.MouseLeave -= OnMouseLeave;
            bar.IsMouseCaptureWithinChanged -= OnInteractionChanged;
            bar.IsKeyboardFocusWithinChanged -= OnInteractionChanged;
            bar.BeginAnimation(UIElement.OpacityProperty, null);
        }
    }
}
