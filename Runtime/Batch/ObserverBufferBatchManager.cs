using System;
using System.Collections.Generic;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Jobs;

namespace DotsObserver.MVVM
{
    internal class ObserverBufferBatchManager<T> : IBatchManager where T : unmanaged, IBufferElementData
    {
        private readonly List<PresentationBufferScope<T>> _wildcard = new();
        private readonly List<PresentationBufferScope<T>> _specific = new();

        private NativeStream _specificStream;
        private NativeArray<SpecificBufferBatchEntry<T>> _specificEntries;
        private NativeArray<Entity> _specificEntities;
        private List<PresentationBufferScope<T>> _specificActiveScopes;

        public int Count => _wildcard.Count + _specific.Count;

        public void Add(PresentationBufferScope<T> scope)
        {
            if (scope.Observer.WatchedEntity == Entity.Null)
            { if (!_wildcard.Contains(scope)) _wildcard.Add(scope); }
            else
            { if (!_specific.Contains(scope)) _specific.Add(scope); }
        }

        public void Remove(PresentationBufferScope<T> scope)
        {
            _wildcard.Remove(scope);
            _specific.Remove(scope);
        }

        public JobHandle ScheduleUpdate(SystemBase system, JobHandle inputDep)
        {
            JobHandle dep = inputDep;

            if (_wildcard.Count > 0)
            {
                var active = BuildActiveList(_wildcard, out var data);
                if (active.Count > 0)
                {
                    var query = system.CheckedStateRef.GetEntityQuery(ComponentType.ReadOnly<T>());
                    var job = new BatchWildcardBufferJob<T>
                    {
                        BufferHandle = system.GetBufferTypeHandle<T>(true),
                        EntityHandle = system.GetEntityTypeHandle(),
                        Observers = data,
                        LastSystemVersion = system.LastSystemVersion,
                        GlobalSystemVersion = system.GlobalSystemVersion
                    };
                    var jh = job.Schedule(query, dep);

                    var cleanup = new BatchWildcardBufferCleanupJob<T>
                    {
                        Observers = data,
                        GlobalSystemVersion = system.GlobalSystemVersion
                    };
                    
                    dep = JobHandle.CombineDependencies(dep, cleanup.Schedule(jh));
                    dep = JobHandle.CombineDependencies(dep, NativeBatchDataDisposeHelper.DisposeAsync(ref data, dep));
                }
                else data.Dispose();
            }

            if (_specific.Count > 0)
            {
                _specificActiveScopes = BuildSpecificEntries(
                    _specific, out _specificEntries, out _specificEntities);

                if (_specificEntries.Length > 0)
                {
                    _specificStream = new NativeStream(_specificEntries.Length, Allocator.TempJob);

                    var job = new BatchSpecificBufferJob<T>
                    {
                        Entities            = _specificEntities,
                        Entries             = _specificEntries,
                        Lookup              = system.GetBufferLookup<T>(true),
                        EventStream         = _specificStream.AsWriter(),
                        GlobalSystemVersion = system.GlobalSystemVersion
                    };
                    dep = JobHandle.CombineDependencies(dep, job.Schedule(_specificEntries.Length, 32, dep));
                }
                else
                {
                    _specificEntries.Dispose();
                    _specificEntities.Dispose();
                    _specificActiveScopes = null;
                }
            }

            return dep;
        }

        public void Flush(SystemBase system)
        {
            foreach (var s in _wildcard)
            {
                if (!s.IsEnabled) continue;
                try { s.FlushInternal(system, Allocator.Temp); }
                catch (Exception ex) { UnityEngine.Debug.LogError($"[DotsObserver] MVVM tick error: {ex}"); }
            }
            
            if (_specificActiveScopes != null && _specificStream.IsCreated)
            {
                var reader = _specificStream.AsReader();
                for (int i = 0; i < _specificActiveScopes.Count; i++)
                {
                    var obs    = _specificActiveScopes[i].Observer;
                    var entity = _specificEntities[i];
                    var entry  = _specificEntries[i];

                    int count     = reader.BeginForEachIndex(i);
                    int maxEvents = entry.Config.MaxEventsPerFrame > 0 ? entry.Config.MaxEventsPerFrame : int.MaxValue;
                    int toRead    = count < maxEvents ? count : maxEvents;
                    for (int j = 0; j < toRead; j++)
                        obs.Events.Enqueue(reader.Read<BufferChangeEvent<T>>());
                    for (int j = toRead; j < count; j++)
                        reader.Read<BufferChangeEvent<T>>();
                    reader.EndForEachIndex();

                    var stateMap = obs.State;
                    if (entry.EntityExisted != 0)
                        stateMap[entity] = new ObserverBufferState<T>
                            { SnapshotHash = entry.SnapshotHash, SnapshotLength = entry.SnapshotLength, Exists = 1 };
                    else
                        stateMap.Remove(entity);
                }
                _specificStream.Dispose();
                _specificEntries.Dispose();
                _specificEntities.Dispose();
                _specificActiveScopes = null;
            }
            
            foreach (var s in _specific)
            {
                if (!s.IsEnabled) continue;
                try { s.FlushInternal(system, Allocator.Temp); }
                catch (Exception ex) { UnityEngine.Debug.LogError($"[DotsObserver] MVVM tick error: {ex}"); }
            }
        }

        private List<PresentationBufferScope<T>> BuildActiveList(List<PresentationBufferScope<T>> source, out NativeArray<ObserverBufferBatchData<T>> data)
        {
            var active = new List<PresentationBufferScope<T>>(source.Count);
            for (int i = 0; i < source.Count; i++)
            {
                var s = source[i];
                if (!s.IsEnabled) continue;
                var obs = s.Observer;
                obs.IncrementFrameCounter();
                if (obs.FrameCounter < obs.Config.UpdateInterval) continue;
                obs.ResetFrameCounter();
                active.Add(s);
            }

            data = new NativeArray<ObserverBufferBatchData<T>>(active.Count, Allocator.TempJob);
            for (int i = 0; i < active.Count; i++)
            {
                var obs = active[i].Observer;
                obs.ClearCurrentSet();
                obs.ResetEventCounter();
                data[i] = new ObserverBufferBatchData<T>
                {
                    WatchedEntity = obs.WatchedEntity,
                    Config = obs.Config,
                    State = obs.State,
                    CurrentSet = obs.CurrentSet,
                    Events = obs.Events.AsParallelWriter(),
                    EventCounter = obs.EventCounter,
                    MaxWriteEvents = obs.MaxWriteEvents
                };
            }
            return active;
        }

        private List<PresentationBufferScope<T>> BuildSpecificEntries(
            List<PresentationBufferScope<T>> source,
            out NativeArray<SpecificBufferBatchEntry<T>> entries,
            out NativeArray<Entity> entities)
        {
            var active = new List<PresentationBufferScope<T>>(source.Count);
            for (int i = 0; i < source.Count; i++)
            {
                var s = source[i];
                if (!s.IsEnabled) continue;
                var obs = s.Observer;
                obs.IncrementFrameCounter();
                if (obs.FrameCounter < obs.Config.UpdateInterval) continue;
                obs.ResetFrameCounter();
                active.Add(s);
            }

            entries  = new NativeArray<SpecificBufferBatchEntry<T>>(active.Count, Allocator.TempJob);
            entities = new NativeArray<Entity>(active.Count, Allocator.TempJob);

            for (int i = 0; i < active.Count; i++)
            {
                var obs = active[i].Observer;
                obs.ResetEventCounter();
                entities[i] = obs.WatchedEntity;

                bool existed = obs.State.TryGetValue(obs.WatchedEntity, out var state);
                entries[i] = new SpecificBufferBatchEntry<T>
                {
                    Config         = obs.Config,
                    SnapshotHash   = existed ? state.SnapshotHash   : 0,
                    SnapshotLength = existed ? state.SnapshotLength : 0,
                    EntityExisted  = (byte)(existed ? 1 : 0),
                };
            }

            return active;
        }
    }

    [BurstCompile]
    internal struct BatchWildcardBufferJob<T> : IJobChunk where T : unmanaged, IBufferElementData
    {
        [ReadOnly] public BufferTypeHandle<T> BufferHandle;
        [ReadOnly] public EntityTypeHandle EntityHandle;
        public NativeArray<ObserverBufferBatchData<T>> Observers;
        public uint LastSystemVersion;
        public uint GlobalSystemVersion;

        public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex,
            bool useEnabledMask, in v128 chunkEnabledMask)
        {
            bool chunkDirty = chunk.DidChange(ref BufferHandle, LastSystemVersion);

            var bufferAccessor = chunk.GetBufferAccessor(ref BufferHandle);
            var entities = chunk.GetNativeArray(EntityHandle);
            var enumerator = new ChunkEntityEnumerator(useEnabledMask, chunkEnabledMask, chunk.Count);

            while (enumerator.NextEntityIndex(out int i))
            {
                var entity = entities[i];
                var buffer = bufferAccessor[i];
                uint hash = BufferHashUtility.ComputeHash(buffer);
                int len = buffer.Length;

                for (int o = 0; o < Observers.Length; o++)
                {
                    var obs = Observers[o];
                    obs.CurrentSet.TryAdd(entity, 1);

                    if (!chunkDirty && obs.Config.ChangeDetection != ChangeDetectionMode.EqualsCheck) continue;

                    if (obs.State.TryGetValue(entity, out var state))
                    {
                        bool changed = obs.Config.ChangeDetection == ChangeDetectionMode.ChangeFilterOnly
                            || (hash != state.SnapshotHash || len != state.SnapshotLength);

                        if (changed)
                        {
                            if (!EventCapacityUtility.TryReserveSlot(obs.EventCounter, obs.MaxWriteEvents)) continue;

                            obs.Events.Enqueue(new BufferChangeEvent<T>
                            {
                                Entity = entity,
                                Type = ChangeEventType.Changed,
                                SystemVersion = GlobalSystemVersion
                            });
                            state.SnapshotHash = hash;
                            state.SnapshotLength = len;
                            obs.State[entity] = state;
                        }
                    }
                    else
                    {
                        if (obs.Config.TrackEntityLifecycle)
                        {
                            if (!EventCapacityUtility.TryReserveSlot(obs.EventCounter, obs.MaxWriteEvents)) continue;
                            obs.Events.Enqueue(new BufferChangeEvent<T>
                            {
                                Entity = entity,
                                Type = ChangeEventType.Created,
                                SystemVersion = GlobalSystemVersion
                            });
                        }
                        obs.State.Add(entity, new ObserverBufferState<T>
                        {
                            SnapshotHash = hash,
                            SnapshotLength = len,
                            Exists = 1
                        });
                    }
                }
            }
        }
    }

    [BurstCompile]
    internal struct BatchWildcardBufferCleanupJob<T> : IJob where T : unmanaged, IBufferElementData
    {
        [NativeDisableContainerSafetyRestriction] public NativeArray<ObserverBufferBatchData<T>> Observers;
        public uint GlobalSystemVersion;

        public void Execute()
        {
            for (int o = 0; o < Observers.Length; o++)
            {
                var obs = Observers[o];
                var keys = obs.State.GetKeyArray(Allocator.Temp);
                for (int k = 0; k < keys.Length; k++)
                {
                    var entity = keys[k];
                    if (!obs.CurrentSet.ContainsKey(entity))
                    {
                        if (obs.Config.TrackEntityLifecycle)
                        {
                            if (EventCapacityUtility.TryReserveSlot(obs.EventCounter, obs.MaxWriteEvents))
                            {
                                obs.Events.Enqueue(new BufferChangeEvent<T>
                                {
                                    Entity = entity,
                                    Type = ChangeEventType.Destroyed,
                                    SystemVersion = GlobalSystemVersion
                                });
                            }
                        }
                        obs.State.Remove(entity);
                    }
                }
                keys.Dispose();
            }
        }
    }

    internal struct SpecificBufferBatchEntry<T> where T : unmanaged, IBufferElementData
    {
        public ObserverConfig Config;
        public uint           SnapshotHash;
        public int            SnapshotLength;
        public byte           EntityExisted;
    }

    [BurstCompile]
    internal struct BatchSpecificBufferJob<T> : IJobParallelFor where T : unmanaged, IBufferElementData
    {
        [ReadOnly] public NativeArray<Entity> Entities;
        [NativeDisableParallelForRestriction] public NativeArray<SpecificBufferBatchEntry<T>> Entries;
        [ReadOnly] public BufferLookup<T> Lookup;
        public NativeStream.Writer EventStream;
        public uint GlobalSystemVersion;

        public void Execute(int index)
        {
            EventStream.BeginForEachIndex(index);

            var entity  = Entities[index];
            var entry   = Entries[index];
            bool updated = false;

            if (Lookup.HasBuffer(entity))
            {
                var buffer = Lookup[entity];
                uint hash  = BufferHashUtility.ComputeHash(buffer);
                int  len   = buffer.Length;

                if (entry.EntityExisted != 0)
                {
                    bool changed = entry.Config.ChangeDetection == ChangeDetectionMode.ChangeFilterOnly
                        || hash != entry.SnapshotHash || len != entry.SnapshotLength;

                    if (changed)
                    {
                        EventStream.Write(new BufferChangeEvent<T>
                            { Entity = entity, Type = ChangeEventType.Changed, SystemVersion = GlobalSystemVersion });
                        entry.SnapshotHash   = hash;
                        entry.SnapshotLength = len;
                        updated = true;
                    }
                }
                else
                {
                    if (entry.Config.TrackEntityLifecycle)
                        EventStream.Write(new BufferChangeEvent<T>
                            { Entity = entity, Type = ChangeEventType.Created, SystemVersion = GlobalSystemVersion });

                    entry.SnapshotHash   = hash;
                    entry.SnapshotLength = len;
                    entry.EntityExisted  = 1;
                    updated = true;
                }
            }
            else if (entry.EntityExisted != 0)
            {
                if (entry.Config.TrackEntityLifecycle)
                    EventStream.Write(new BufferChangeEvent<T>
                        { Entity = entity, Type = ChangeEventType.Destroyed, SystemVersion = GlobalSystemVersion });

                entry.EntityExisted = 0;
                updated = true;
            }

            if (updated)
                Entries[index] = entry;

            EventStream.EndForEachIndex();
        }
    }
}