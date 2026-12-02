using System;

namespace OPEN_LRD.Desktop.Mvvm
{
    /// <summary>
    /// Optional bridge allowing UI hosts (such as WPF's CommandManager) to participate in command requerying
    /// without coupling MVVM commands or ViewModels to UI presentation assemblies.
    /// </summary>
    public static class CommandRequeryHook
    {
        /// <summary>Gets or sets the callback used to subscribe an event handler to UI requery notifications.</summary>
        public static Action<EventHandler>? Subscribe { get; set; }

        /// <summary>Gets or sets the callback used to unsubscribe an event handler from UI requery notifications.</summary>
        public static Action<EventHandler>? Unsubscribe { get; set; }

        /// <summary>Gets or sets the callback used to request an immediate UI command requery.</summary>
        public static Action? Invalidate { get; set; }
    }
}
