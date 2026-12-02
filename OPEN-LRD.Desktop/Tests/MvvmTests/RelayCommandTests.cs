using OPEN_LRD.Desktop.Mvvm;

namespace OPEN_LRD.Desktop.Tests.MvvmTests
{
    public static class RelayCommandTests
    {
        public static void RunAll()
        {
            TestHarness.Run("RelayCommand executes and respects CanExecute", ExecutesAndRespectsCanExecute);
            TestHarness.Run("RelayCommand raises CanExecuteChanged event", RaisesCanExecuteChanged);
            TestHarness.Run("RelayCommand generic executes with typed parameter", GenericExecutesWithTypedParameter);
        }

        private static void ExecutesAndRespectsCanExecute()
        {
            int executionCount = 0;
            bool allowed = false;

            var command = new RelayCommand(() => executionCount++, () => allowed);

            TestHarness.Assert(!command.CanExecute(), "Command should not be executable when allowed is false.");
            command.Execute();
            TestHarness.AssertEqual(0, executionCount, "Execute should not run action when CanExecute is false.");

            allowed = true;
            TestHarness.Assert(command.CanExecute(), "Command should be executable when allowed is true.");
            command.Execute();
            TestHarness.AssertEqual(1, executionCount, "Execute should run action when CanExecute is true.");
        }

        private static void RaisesCanExecuteChanged()
        {
            var command = new RelayCommand(() => { });
            bool eventFired = false;
            command.CanExecuteChanged += (_, _) => eventFired = true;

            command.RaiseCanExecuteChanged();
            TestHarness.Assert(eventFired, "RaiseCanExecuteChanged should fire CanExecuteChanged event.");
        }

        private static void GenericExecutesWithTypedParameter()
        {
            string? captured = null;
            var command = new RelayCommand<string>(param => captured = param, param => param != "forbidden");

            TestHarness.Assert(command.CanExecute("allowed"), "Should allow 'allowed'.");
            TestHarness.Assert(!command.CanExecute("forbidden"), "Should reject 'forbidden'.");

            command.Execute("test-string");
            TestHarness.AssertEqual("test-string", captured, "Generic command should capture the passed parameter.");
        }
    }
}
