using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;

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

            var inputDep = CheckedStateRef.Dependency;
            var handles = new NativeList<JobHandle>(64, Allocator.Temp);
            
            foreach (var batch in BatchRegistry.GetAllComponentBatches())
            {
                if (batch.Count == 0) continue;
                try { handles.Add(batch.ScheduleUpdate(this, inputDep)); }
                catch (Exception ex) { UnityEngine.Debug.LogError($"[DotsObserver] Component batch schedule error: {ex}"); }
            }
            
            foreach (var batch in BatchRegistry.GetAllBufferBatches())
            {
                if (batch.Count == 0) continue;
                try { handles.Add(batch.ScheduleUpdate(this, inputDep)); }
                catch (Exception ex) { UnityEngine.Debug.LogError($"[DotsObserver] Buffer batch schedule error: {ex}"); }
            }
            
            for (int i = _scopes.Count - 1; i >= 0; i--)
            {
                if (!_scopes[i].IsEnabled) continue;
                try { handles.Add(_scopes[i].ScheduleUpdate(this, inputDep)); }
                catch (Exception ex) { UnityEngine.Debug.LogError($"[DotsObserver] Fallback schedule error at {i}: {ex}"); }
            }

            if (handles.Length > 0)
                CheckedStateRef.Dependency = JobHandle.CombineDependencies(handles.AsArray());
            handles.Dispose();
            
            CheckedStateRef.Dependency.Complete();
            
            foreach (var batch in BatchRegistry.GetAllComponentBatches())
            {
                if (batch.Count == 0) continue;
                try { batch.Flush(this); }
                catch (Exception ex) { UnityEngine.Debug.LogError($"[DotsObserver] Component batch flush error: {ex}"); }
            }
            
            foreach (var batch in BatchRegistry.GetAllBufferBatches())
            {
                if (batch.Count == 0) continue;
                try { batch.Flush(this); }
                catch (Exception ex) { UnityEngine.Debug.LogError($"[DotsObserver] Buffer batch flush error: {ex}"); }
            }
            
            for (int i = _scopes.Count - 1; i >= 0; i--)
            {
                if (!_scopes[i].IsEnabled) continue;
                try { _scopes[i].Flush(this); }
                catch (Exception ex) { UnityEngine.Debug.LogError($"[DotsObserver] Fallback flush error at {i}: {ex}"); }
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
                catch (Exception ex)
                {
                    UnityEngine.Debug.LogError($"[DotsObserver] Scope dispose on shutdown: {ex}");
                }
            }
        }
    }
}