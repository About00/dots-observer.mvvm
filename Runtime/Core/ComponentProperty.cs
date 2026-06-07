using System;
using System.Runtime.CompilerServices;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;

namespace DotsObserver.MVVM
{
    public sealed class ComponentProperty<T> : IDisposable where T : unmanaged, IComponentData
    {
        private T _value;
        private readonly DotsViewModel _owner;
        private readonly string _propertyName;
        private readonly PresentationEntityScope<T> _scope;
        private bool _disposed;

        public T Value => _value;
        public ref readonly T ValueRef => ref _value;

        internal ComponentProperty(DotsViewModel owner, Entity entity, string propertyName, World world)
        {
            _owner = owner ?? throw new ArgumentNullException(nameof(owner));
            _propertyName = propertyName ?? throw new ArgumentNullException(nameof(propertyName));

            _scope = PresentationEntityScope<T>.Create(world, entity, ObserverConfig.Default.With(trackEntityLifecycle: true));

            try
            {
                var em = world.EntityManager;
                if (em.Exists(entity) && em.HasComponent<T>(entity))
                    _value = em.GetComponentData<T>(entity);
            }
            catch (ArgumentException) { }

            _scope.OnCreated += (in Entity e, in T v) => Update(v);
            _scope.OnChanged += (in Entity e, in T p, in T c) => Update(c);
            _scope.OnDestroyed += (in Entity e, in T l) => Update(default);
        }

        private void Update(T newValue)
        {
            if (FastEquals(in _value, in newValue)) return;
            _value = newValue;
            _owner.RaisePropertyChanged(_propertyName);
        }

        private static unsafe bool FastEquals(in T a, in T b)
        {
            void* pa = Unsafe.AsPointer(ref Unsafe.AsRef(in a));
            void* pb = Unsafe.AsPointer(ref Unsafe.AsRef(in b));
            return UnsafeUtility.MemCmp(pa, pb, UnsafeUtility.SizeOf<T>()) == 0;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _scope?.Dispose();
        }
    }
}