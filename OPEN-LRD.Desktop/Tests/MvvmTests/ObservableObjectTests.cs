using System.Collections.Generic;
using OPEN_LRD.Desktop.Mvvm;

namespace OPEN_LRD.Desktop.Tests.MvvmTests
{
    public static class ObservableObjectTests
    {
        private class SampleModel : ObservableObject
        {
            private string name = "Initial";
            private int count;

            public string Name
            {
                get => name;
                set => SetProperty(ref name, value);
            }

            public int Count
            {
                get => count;
                set => SetProperty(ref count, value);
            }
        }

        public static void RunAll()
        {
            TestHarness.Run("ObservableObject notifies on property change", NotifiesOnPropertyChange);
            TestHarness.Run("ObservableObject suppresses notification on identical value", SuppressesOnIdenticalValue);
            TestHarness.Run("ObservableObject raises PropertyChanging before PropertyChanged", RaisesChangingBeforeChanged);
        }

        private static void NotifiesOnPropertyChange()
        {
            var model = new SampleModel();
            var changedProperties = new List<string>();
            model.PropertyChanged += (_, e) => changedProperties.Add(e.PropertyName!);

            model.Name = "Updated";
            model.Count = 42;

            TestHarness.AssertEqual(2, changedProperties.Count, "Two properties should have fired changed events.");
            TestHarness.AssertEqual("Name", changedProperties[0], "First property changed should be Name.");
            TestHarness.AssertEqual("Count", changedProperties[1], "Second property changed should be Count.");
            TestHarness.AssertEqual("Updated", model.Name, "Name value should be Updated.");
            TestHarness.AssertEqual(42, model.Count, "Count value should be 42.");
        }

        private static void SuppressesOnIdenticalValue()
        {
            var model = new SampleModel { Name = "Same" };
            int fireCount = 0;
            model.PropertyChanged += (_, _) => fireCount++;

            model.Name = "Same";
            TestHarness.AssertEqual(0, fireCount, "PropertyChanged should not fire when value is identical.");
        }

        private static void RaisesChangingBeforeChanged()
        {
            var model = new SampleModel();
            string capturedChangingValue = string.Empty;
            string capturedChangedValue = string.Empty;

            model.PropertyChanging += (_, e) =>
            {
                if (e.PropertyName == nameof(SampleModel.Name))
                {
                    capturedChangingValue = model.Name;
                }
            };

            model.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(SampleModel.Name))
                {
                    capturedChangedValue = model.Name;
                }
            };

            model.Name = "NewValue";

            TestHarness.AssertEqual("Initial", capturedChangingValue, "PropertyChanging should observe the old value.");
            TestHarness.AssertEqual("NewValue", capturedChangedValue, "PropertyChanged should observe the new value.");
        }
    }
}
