using System;
using System.Collections.Generic;
using Unity.Entities;

namespace DotsObserver.MVVM
{
    public static class DotsBinding
    {
        public static IDisposable Bind<T, TProp>(
            Entity entity,
            World world,
            Func<TProp> getter,
            Action<TProp> setter,
            string propertyName,
            Func<T, TProp> selector,
            Action<string> onPropertyChanged,
            IEqualityComparer<TProp> comparer = null)
            where T : unmanaged, IComponentData
        {
            if (world == null || !world.IsCreated)
                throw new ArgumentException("[DotsObserver] World is null or not created.", nameof(world));
            if (getter == null) throw new ArgumentNullException(nameof(getter));
            if (setter == null) throw new ArgumentNullException(nameof(setter));
            if (selector == null) throw new ArgumentNullException(nameof(selector));
            if (propertyName == null) throw new ArgumentNullException(nameof(propertyName));
            if (onPropertyChanged == null) throw new ArgumentNullException(nameof(onPropertyChanged));

            comparer ??= EqualityComparer<TProp>.Default;

            var scope = PresentationEntityScope<T>.Create(world, entity, ObserverConfig.Default.With(trackEntityLifecycle: true));

            try
            {
                var em = world.EntityManager;
                if (em.Exists(entity) && em.HasComponent<T>(entity))
                    setter(selector(em.GetComponentData<T>(entity)));
            }
            catch (ArgumentException) { }

            var handler = BindingHandler<T, TProp>.Rent();
            handler.Getter = getter;
            handler.Setter = setter;
            handler.PropertyName = propertyName;
            handler.Selector = selector;
            handler.OnPropertyChanged = onPropertyChanged;
            handler.Comparer = comparer;

            scope.OnCreated += handler.OnCreated;
            scope.OnChanged += handler.OnChanged;

            return new BindingDisposable<T, TProp>(scope, handler);
        }

        private sealed class BindingDisposable<T, TProp> : IDisposable where T : unmanaged, IComponentData
        {
            private PresentationEntityScope<T> _scope;
            private BindingHandler<T, TProp> _handler;

            internal BindingDisposable(PresentationEntityScope<T> scope, BindingHandler<T, TProp> handler)
            {
                _scope = scope;
                _handler = handler;
            }

            public void Dispose()
            {
                if (_scope != null)
                {
                    _scope.Dispose();
                    _scope = null;
                }
                if (_handler != null)
                {
                    BindingHandler<T, TProp>.Return(_handler);
                    _handler = null;
                }
            }
        }
    }
}