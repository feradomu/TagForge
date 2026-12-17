using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace CueForge.Models;

public sealed class BulkObservableCollection<T> : ObservableCollection<T>
{
    public void AddRange(IEnumerable<T> items)
    {
        var added = false;
        CheckReentrancy();
        foreach (var item in items)
        {
            Items.Add(item);
            added = true;
        }
        if (!added) return;
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}
