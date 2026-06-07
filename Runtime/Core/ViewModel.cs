using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace DotsObserver.MVVM
{
    public abstract class ViewModel : INotifyPropertyChanged
    {
        private static readonly Dictionary<string, PropertyChangedEventArgs> _argsCache = new();

        public event PropertyChangedEventHandler PropertyChanged;

        protected void NotifyPropertyChanged([CallerMemberName] string propertyName = null)
        {
            if (string.IsNullOrEmpty(propertyName)) return;
            if (!_argsCache.TryGetValue(propertyName, out var args))
                _argsCache[propertyName] = args = new PropertyChangedEventArgs(propertyName);
            PropertyChanged?.Invoke(this, args);
        }
    }
}