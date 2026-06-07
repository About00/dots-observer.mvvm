using System;
using System.Collections.Generic;
using Unity.Entities;
using UnityEngine.Pool;

namespace DotsObserver.MVVM
{
    internal sealed class BindingHandler<T, TProp> where T : unmanaged, IComponentData
    {
        internal Func<TProp> Getter;
        internal Action<TProp> Setter;
        internal string PropertyName;
        internal Func<T, TProp> Selector;
        internal Action<string> OnPropertyChanged;
        internal IEqualityComparer<TProp> Comparer;
        
        internal void OnCreated(in Entity _, in T current)
        {
            var newValue = Selector(current);
            if (!Comparer.Equals(Getter(), newValue))
            {
                Setter(newValue);
                OnPropertyChanged(PropertyName);
            }
        }

        internal void OnChanged(in Entity _, in T prev, in T current)
        {
            var newValue = Selector(current);
            if (!Comparer.Equals(Getter(), newValue))
            {
                Setter(newValue);
                OnPropertyChanged(PropertyName);
            }
        }

        internal void Clear()
        {
            Getter = null;
            Setter = null;
            PropertyName = null;
            Selector = null;
            OnPropertyChanged = null;
            Comparer = null;
        }

        private static readonly ObjectPool<BindingHandler<T, TProp>> _pool =
            new ObjectPool<BindingHandler<T, TProp>>(
            createFunc: () => new BindingHandler<T, TProp>(),
            actionOnRelease: h => h.Clear(),
            collectionCheck: false,
            defaultCapacity: 4,
            maxSize: 32);

        internal static BindingHandler<T, TProp> Rent() => _pool.Get();
        internal static void Return(BindingHandler<T, TProp> handler) => _pool.Release(handler);
    }
}