using System;

namespace OPEN_LRD.Desktop.Tests
{
    public static class TestHarness
    {
        public static int Passed { get; private set; }
        public static int Failed { get; private set; }

        public static void Reset()
        {
            Passed = 0;
            Failed = 0;
        }

        public static void Run(string testName, Action testAction)
        {
            try
            {
                testAction();
                Passed++;
                Console.WriteLine($"PASS {testName}");
            }
            catch (Exception ex)
            {
                Failed++;
                Console.WriteLine($"FAIL {testName}: {ex.Message}");
                Console.WriteLine(ex.StackTrace);
            }
        }

        public static void Assert(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException($"Assertion failed: {message}");
            }
        }

        public static void AssertEqual<T>(T expected, T actual, string message)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
            {
                throw new InvalidOperationException($"Assertion failed: {message}. Expected: '{expected}', Actual: '{actual}'");
            }
        }

        public static void AssertNull(object? obj, string message)
        {
            if (obj is not null)
            {
                throw new InvalidOperationException($"Assertion failed: {message}. Expected null, but was: '{obj}'");
            }
        }

        public static void AssertNotNull(object? obj, string message)
        {
            if (obj is null)
            {
                throw new InvalidOperationException($"Assertion failed: {message}. Expected not-null, but was null.");
            }
        }

        public static void AssertThrows<TException>(Action action, string message) where TException : Exception
        {
            try
            {
                action();
            }
            catch (TException)
            {
                return; // Expected
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Assertion failed: {message}. Expected exception {typeof(TException).Name}, but caught {ex.GetType().Name}: {ex.Message}");
            }

            throw new InvalidOperationException($"Assertion failed: {message}. Expected exception {typeof(TException).Name}, but no exception was thrown.");
        }
    }
}
