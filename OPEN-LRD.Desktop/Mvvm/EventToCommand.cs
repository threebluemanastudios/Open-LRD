using System;
using System.Reflection;
using System.Windows;
using System.Windows.Input;

namespace OPEN_LRD.Desktop.Mvvm
{
    /// <summary>
    /// Attached behavior that invokes an <see cref="ICommand"/> when a specified routed or CLR event occurs.
    /// </summary>
    public static class EventToCommand
    {
        /// <summary>Identifies the EventName attached property.</summary>
        public static readonly DependencyProperty EventNameProperty =
            DependencyProperty.RegisterAttached(
                "EventName",
                typeof(string),
                typeof(EventToCommand),
                new PropertyMetadata(null, OnEventConfigChanged));

        /// <summary>Identifies the Command attached property.</summary>
        public static readonly DependencyProperty CommandProperty =
            DependencyProperty.RegisterAttached(
                "Command",
                typeof(ICommand),
                typeof(EventToCommand),
                new PropertyMetadata(null, OnEventConfigChanged));

        /// <summary>Identifies the CommandParameter attached property.</summary>
        public static readonly DependencyProperty CommandParameterProperty =
            DependencyProperty.RegisterAttached(
                "CommandParameter",
                typeof(object),
                typeof(EventToCommand),
                new PropertyMetadata(null));

        private static readonly DependencyProperty SubscriptionProperty =
            DependencyProperty.RegisterAttached(
                "Subscription",
                typeof(EventSubscription),
                typeof(EventToCommand),
                new PropertyMetadata(null));

        /// <summary>Gets the EventName property value.</summary>
        public static string? GetEventName(DependencyObject obj) => (string?)obj.GetValue(EventNameProperty);

        /// <summary>Sets the EventName property value.</summary>
        public static void SetEventName(DependencyObject obj, string? value) => obj.SetValue(EventNameProperty, value);

        /// <summary>Gets the Command property value.</summary>
        public static ICommand? GetCommand(DependencyObject obj) => (ICommand?)obj.GetValue(CommandProperty);

        /// <summary>Sets the Command property value.</summary>
        public static void SetCommand(DependencyObject obj, ICommand? value) => obj.SetValue(CommandProperty, value);

        /// <summary>Gets the CommandParameter property value.</summary>
        public static object? GetCommandParameter(DependencyObject obj) => obj.GetValue(CommandParameterProperty);

        /// <summary>Sets the CommandParameter property value.</summary>
        public static void SetCommandParameter(DependencyObject obj, object? value) => obj.SetValue(CommandParameterProperty, value);

        private static void OnEventConfigChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not UIElement element)
            {
                return;
            }

            if (element.GetValue(SubscriptionProperty) is EventSubscription existing)
            {
                existing.Detach();
                element.ClearValue(SubscriptionProperty);
            }

            string? eventName = GetEventName(element);
            ICommand? command = GetCommand(element);
            if (string.IsNullOrWhiteSpace(eventName) || command is null)
            {
                return;
            }

            EventInfo? eventInfo = element.GetType().GetEvent(eventName, BindingFlags.Public | BindingFlags.Instance);
            if (eventInfo?.EventHandlerType is null)
            {
                return;
            }

            var proxy = new EventSubscription(element, eventInfo);
            proxy.Attach();
            element.SetValue(SubscriptionProperty, proxy);
        }

        private sealed class EventSubscription
        {
            private static readonly MethodInfo HandlerMethod =
                typeof(EventSubscription).GetMethod(nameof(OnEvent), BindingFlags.Public | BindingFlags.Instance)!;

            private readonly UIElement element;
            private readonly EventInfo eventInfo;
            private readonly Delegate handler;

            public EventSubscription(UIElement element, EventInfo eventInfo)
            {
                this.element = element;
                this.eventInfo = eventInfo;
                handler = Delegate.CreateDelegate(eventInfo.EventHandlerType!, this, HandlerMethod);
            }

            public void Attach() => eventInfo.AddEventHandler(element, handler);

            public void Detach() => eventInfo.RemoveEventHandler(element, handler);

            public void OnEvent(object? sender, EventArgs args)
            {
                ICommand? cmd = GetCommand(element);
                object? param = GetCommandParameter(element) ?? args;
                if (cmd is not null && cmd.CanExecute(param))
                {
                    cmd.Execute(param);
                }
            }
        }
    }
}
