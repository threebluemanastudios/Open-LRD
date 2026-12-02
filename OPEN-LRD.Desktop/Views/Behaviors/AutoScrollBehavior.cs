using System;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;

namespace OPEN_LRD.Desktop.Views.Behaviors
{
    /// <summary>
    /// Attached behavior that keeps a TextBox scrolled to its end while new text arrives.
    /// Auto-scroll pauses when the user scrolls away from the bottom and resumes when they scroll back to it.
    /// </summary>
    public static class AutoScrollBehavior
    {
        // Distance from the bottom (in device-independent pixels) still treated as "at the bottom".
        private const double BottomTolerance = 2.0;

        /// <summary>Set to true on a TextBox to enable auto-scroll.</summary>
        public static readonly DependencyProperty IsEnabledProperty =
            DependencyProperty.RegisterAttached("IsEnabled", typeof(bool), typeof(AutoScrollBehavior),
                new PropertyMetadata(false, OnIsEnabledChanged));

        private static readonly ConditionalWeakTable<TextBox, State> states = new();

        /// <summary>Gets the auto-scroll flag.</summary>
        public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);

        /// <summary>Sets the auto-scroll flag.</summary>
        public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);

        private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not TextBox box) return;
            State state = states.GetValue(box, _ => new State());
            if ((bool)e.NewValue)
            {
                box.TextChanged += OnTextChanged;
                box.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(OnScrollChanged));
            }
            else
            {
                box.TextChanged -= OnTextChanged;
                box.RemoveHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(OnScrollChanged));
                state.FollowingEnd = true;
            }
        }

        private static void OnTextChanged(object sender, TextChangedEventArgs e)
        {
            if (sender is not TextBox box) return;
            State state = states.GetValue(box, _ => new State());
            // Empty text means a new run, so start following again.
            if (box.Text.Length == 0) state.FollowingEnd = true;
            if (state.FollowingEnd) box.ScrollToEnd();
        }

        private static void OnScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (sender is not TextBox box) return;
            // Growth or shrink of the content is not a user action. Only update the state on real viewport moves.
            if (e.ExtentHeightChange != 0 || e.ViewportHeightChange != 0) return;
            if (e.VerticalChange == 0) return;

            State state = states.GetValue(box, _ => new State());
            double distanceFromBottom = e.ExtentHeight - e.ViewportHeight - e.VerticalOffset;
            state.FollowingEnd = distanceFromBottom <= BottomTolerance;
        }

        private sealed class State
        {
            public bool FollowingEnd = true;
        }
    }
}
