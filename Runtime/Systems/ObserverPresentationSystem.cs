using System.Collections.Generic;
using Unity.Entities;

namespace DotsObserver.MVVM
{
    /// <summary>
    /// Единственная managed SystemBase в PresentationSystemGroup,
    /// через которую все MVVM scope'ы синхронизируются с ECS.
    /// </summary>
    [UpdateInGroup(typeof(PresentationSystemGroup))]
    public partial class ObserverPresentationSystem : SystemBase
    {
        private readonly List<IPresentationEntityScope> _scopes = new();
        private bool _isShuttingDown;

        public static ObserverPresentationSystem GetOrCreate(World world)
        {
            if (world == null || !world.IsCreated) return null;
            var sys = world.GetExistingSystemManaged<ObserverPresentationSystem>();
            if (sys == null)
                sys = world.GetOrCreateSystemManaged<ObserverPresentationSystem>();
            return sys;
        }

        internal void Register(IPresentationEntityScope scope)
        {
            if (scope == null || _scopes.Contains(scope)) return;
            _scopes.Add(scope);
        }

        internal void Unregister(IPresentationEntityScope scope)
        {
            _scopes.Remove(scope);
        }

        protected override void OnUpdate()
        {
#if !DOTS_OBSERVER_MANUAL_FLUSH
            if (_isShuttingDown) return;

            for (int i = _scopes.Count - 1; i >= 0; i--)
            {
                try
                {
                    _scopes[i].UpdateAndFlush(this);
                }
                catch (System.Exception ex)
                {
                    UnityEngine.Debug.LogError($"[DotsObserver] MVVM tick error: {ex}");
                }
            }
#endif
        }

        protected override void OnDestroy()
        {
            _isShuttingDown = true;
            
            var snapshot = _scopes.ToArray();
            _scopes.Clear();

            foreach (var scope in snapshot)
            {
                try
                {
                    scope?.Dispose();
                }
                catch (System.Exception ex)
                {
                    UnityEngine.Debug.LogError($"[DotsObserver] Scope dispose on shutdown: {ex}");
                }
            }
        }
    }
}