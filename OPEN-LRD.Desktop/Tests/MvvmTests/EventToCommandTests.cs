using System;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using OPEN_LRD.Desktop.Mvvm;

namespace OPEN_LRD.Desktop.Tests.MvvmTests
{
    public static class EventToCommandTests
    {
        public static void RunAll()
        {
            TestHarness.Run("EventToCommand attaches, invokes command with parameter, and detaches cleanly", AttachInvokeAndDetachTest);
        }

        private static void AttachInvokeAndDetachTest()
        {
            Exception? caught = null;
            string? receivedParam = null;
            int fireCount = 0;

            var thread = new Thread(() =>
            {
                try
                {
                    var btn = new Button();
                    var cmd = new RelayCommand<string>(p =>
                    {
                        fireCount++;
                        receivedParam = p;
                    });

                    EventToCommand.SetCommandParameter(btn, "hello-mvvm");
                    EventToCommand.SetEventName(btn, nameof(Button.Click));
                    EventToCommand.SetCommand(btn, cmd);

                    btn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

                    // Detach by clearing command and verify it no longer fires
                    EventToCommand.SetCommand(btn, null);
                    btn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                catch (Exception ex)
                {
                    caught = ex;
                }
            });

            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();

            if (caught is not null)
            {
                throw new InvalidOperationException($"EventToCommand failed: {caught.Message}", caught);
            }

            TestHarness.AssertEqual(1, fireCount, "Command should have executed once before detach.");
            TestHarness.AssertEqual("hello-mvvm", receivedParam, "CommandParameter should be forwarded.");
        }
    }
}
