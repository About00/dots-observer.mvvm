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
    internal class ObserverEnableableBatchManager<T> : IBatchManager<T> where T : unmanaged, IComponentData, IEnableableComponent
    {
        private readonly List<PresentationEntityScope<T>> _wildcard = new();
        private readonly List<PresentationEntityScope<T>> _specific = new();

        private NativeStream _specificStream;
        private NativeArray<SpecificEnableableBatchEntry<T>> _specificEntries;
        private NativeArray<Entity> _specificEntities;
        private List<PresentationEntityScope<T>> _specificActiveScopes;

        public int Count => _wildcard.Count + _specific.Count;

        public void Add(PresentationEntityScope<T> scope)
        {
            if (scope.Observer.WatchedEntity == Entity.Null)
            { if (!_wildcard.Contains(scope)) _wildcard.Add(scope); }
            else
            { if (!_specific.Contains(scope)) _specific.Add(scope); }
        }

        public void Remove(PresentationEntityScope<T> scope)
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
                    var builder = new EntityQueryBuilder(Allocator.Temp).WithAll<T>()
                        .WithOptions(EntityQueryOptions.IgnoreComponentEnabledState);
                    var query = system.CheckedStateRef.GetEntityQuery(builder);
                    builder.Dispose();

                    int entityCount  = query.CalculateEntityCount();
                    var seenEntities = new NativeParallelHashMap<Entity, byte>(
                        entityCount > 64 ? entityCount : 64, Allocator.TempJob);
                    var records      = new NativeQueue<WildcardEnableableChunkRecord<T>>(Allocator.TempJob);

                    var job = new BatchWildcardEnableableParallelJob<T>
                    {
                        ComponentHandle     = system.GetComponentTypeHandle<T>(true),
                        EntityHandle        = system.GetEntityTypeHandle(),
                        Observers           = data,
                        LastSystemVersion   = system.LastSystemVersion,
                        GlobalSystemVersion = system.GlobalSystemVersion,
                        SeenEntities        = seenEntities.AsParallelWriter(),
                        Records             = records.AsParallelWriter()
                    };
                    var jh = job.ScheduleParallel(query, dep);

                    var cleanup = new BatchWildcardEnableableParallelCleanupJob<T>
                    {
                        Observers           = data,
                        SeenEntities        = seenEntities,
                        Records             = records,
                        GlobalSystemVersion = system.GlobalSystemVersion
                    };
                    var cleanupJh = cleanup.Schedule(jh);

                    dep = JobHandle.CombineDependencies(dep, cleanupJh);
                    dep = JobHandle.CombineDependencies(dep, seenEntities.Dispose(cleanupJh));
                    dep = JobHandle.CombineDependencies(dep, records.Dispose(cleanupJh));
                    dep = JobHandle.CombineDependencies(dep, NativeBatchDataDisposeHelper.DisposeAsync(ref data, cleanupJh));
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
                    var job = new BatchSpecificEnableableJob<T>
                    {
                        Entities    = _specificEntities,
                        Entries     = _specificEntries,
                        Lookup      = system.GetComponentLookup<T>(true),
                        EventStream = _specificStream.AsWriter(),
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
                        obs.Events.Enqueue(reader.Read<ChangeEvent<T>>());
                    for (int j = toRead; j < count; j++)
                        reader.Read<ChangeEvent<T>>();
                    reader.EndForEachIndex();

                    var stateMap = obs.State;
                    if (entry.EntityExisted != 0)
                        stateMap[entity] = new ObserverEntityState<T>
                            { PreviousValue = entry.PreviousValue, Exists = 1, WasEnabled = entry.WasEnabled };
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

        private List<PresentationEntityScope<T>> BuildActiveList(List<PresentationEntityScope<T>> source, out NativeArray<ObserverBatchData<T>> data)
        {
            var active = new List<PresentationEntityScope<T>>(source.Count);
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

            data = new NativeArray<ObserverBatchData<T>>(active.Count, Allocator.TempJob);
            for (int i = 0; i < active.Count; i++)
            {
                var obs = active[i].Observer;
                obs.ClearCurrentSet();
                obs.ResetEventCounter();
                data[i] = new ObserverBatchData<T>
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

        private List<PresentationEntityScope<T>> BuildSpecificEntries(
            List<PresentationEntityScope<T>> source,
            out NativeArray<SpecificEnableableBatchEntry<T>> entries,
            out NativeArray<Entity> entities)
        {
            var active = new List<PresentationEntityScope<T>>(source.Count);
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

            entries  = new NativeArray<SpecificEnableableBatchEntry<T>>(active.Count, Allocator.TempJob);
            entities = new NativeArray<Entity>(active.Count, Allocator.TempJob);

            for (int i = 0; i < active.Count; i++)
            {
                var obs = active[i].Observer;
                obs.ResetEventCounter();
                entities[i] = obs.WatchedEntity;

                bool existed = obs.State.TryGetValue(obs.WatchedEntity, out var state);
                entries[i] = new SpecificEnableableBatchEntry<T>
                {
                    Config        = obs.Config,
                    PreviousValue = existed ? state.PreviousValue  : default,
                    EntityExisted = (byte)(existed ? 1 : 0),
                    WasEnabled    = existed ? state.WasEnabled : (byte)1,
                };
            }

            return active;
        }
    }
    
    /// <summary>
    /// Запись для параллельного enableable wildcard-джоба.
    /// IsNowEnabled используется для обновления WasEnabled в состоянии.
    /// </summary>
    internal struct WildcardEnableableChunkRecord<T>
        where T : unmanaged, IComponentData, IEnableableComponent
    {
        public int             ObserverIndex;
        public Entity          Entity;
        public T               PreviousValue;
        public T               NewValue;
        public ChangeEventType EventType;
        public byte            EmitEvent;
        public byte            IsNowEnabled;
    }

    [BurstCompile]
    internal struct BatchWildcardEnableableParallelJob<T> : IJobChunk
        where T : unmanaged, IComponentData, IEnableableComponent
    {
        [ReadOnly] public ComponentTypeHandle<T> ComponentHandle;
        [ReadOnly] public EntityTypeHandle EntityHandle;
        [ReadOnly, NativeDisableContainerSafetyRestriction]
        public NativeArray<ObserverBatchData<T>> Observers;
        public uint LastSystemVersion;
        public uint GlobalSystemVersion;
        public NativeParallelHashMap<Entity, byte>.ParallelWriter SeenEntities;
        public NativeQueue<WildcardEnableableChunkRecord<T>>.ParallelWriter Records;

        public unsafe void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex,
            bool useEnabledMask, in v128 chunkEnabledMask)
        {
            bool chunkDirty = chunk.DidChange(ref ComponentHandle, LastSystemVersion);
            var components  = chunk.GetNativeArray(ref ComponentHandle);
            var entities    = chunk.GetNativeArray(EntityHandle);
            var enumerator  = new ChunkEntityEnumerator(useEnabledMask, chunkEnabledMask, chunk.Count);

            while (enumerator.NextEntityIndex(out int i))
            {
                var entity    = entities[i];
                var current   = components[i];
                bool isEnabled = chunk.IsComponentEnabled(ref ComponentHandle, i);
                SeenEntities.TryAdd(entity, 1);

                for (int o = 0; o < Observers.Length; o++)
                {
                    var obs = Observers[o];
                    bool processChanges = chunkDirty
                        || obs.Config.ChangeDetection == ChangeDetectionMode.EqualsCheck;

                    if (obs.State.TryGetValue(entity, out var state))
                    {
                        if (!processChanges) continue;

                        bool valueChanged = obs.Config.ChangeDetection == ChangeDetectionMode.ChangeFilterOnly
                            || UnsafeUtility.MemCmp(
                                UnsafeUtility.AddressOf(ref current),
                                UnsafeUtility.AddressOf(ref state.PreviousValue),
                                UnsafeUtility.SizeOf<T>()) != 0;
                        bool enableChanged = isEnabled != (state.WasEnabled != 0);

                        if (valueChanged)
                        {
                            byte canEmit = (byte)(EventCapacityUtility
                                .TryReserveSlot(obs.EventCounter, obs.MaxWriteEvents) ? 1 : 0);
                            Records.Enqueue(new WildcardEnableableChunkRecord<T>
                            {
                                ObserverIndex = o,
                                Entity        = entity,
                                PreviousValue = state.PreviousValue,
                                NewValue      = current,
                                EventType     = ChangeEventType.Changed,
                                EmitEvent     = canEmit,
                                IsNowEnabled  = (byte)(isEnabled ? 1 : 0)
                            });
                        }
                        if (enableChanged)
                        {
                            byte canEmit = (byte)(EventCapacityUtility
                                .TryReserveSlot(obs.EventCounter, obs.MaxWriteEvents) ? 1 : 0);
                            Records.Enqueue(new WildcardEnableableChunkRecord<T>
                            {
                                ObserverIndex = o,
                                Entity        = entity,
                                PreviousValue = isEnabled ? default : state.PreviousValue,
                                NewValue      = isEnabled ? current : default,
                                EventType     = isEnabled ? ChangeEventType.Enabled : ChangeEventType.Disabled,
                                EmitEvent     = canEmit,
                                IsNowEnabled  = (byte)(isEnabled ? 1 : 0)
                            });
                        }
                    }
                    else
                    {
                        byte emitCreated = 0;
                        if (obs.Config.TrackEntityLifecycle)
                            emitCreated = (byte)(EventCapacityUtility
                                .TryReserveSlot(obs.EventCounter, obs.MaxWriteEvents) ? 1 : 0);

                        Records.Enqueue(new WildcardEnableableChunkRecord<T>
                        {
                            ObserverIndex = o,
                            Entity        = entity,
                            NewValue      = current,
                            EventType     = ChangeEventType.Created,
                            EmitEvent     = emitCreated,
                            IsNowEnabled  = (byte)(isEnabled ? 1 : 0)
                        });

                        if (!isEnabled)
                        {
                            byte emitDisabled = (byte)(EventCapacityUtility
                                .TryReserveSlot(obs.EventCounter, obs.MaxWriteEvents) ? 1 : 0);
                            Records.Enqueue(new WildcardEnableableChunkRecord<T>
                            {
                                ObserverIndex = o,
                                Entity        = entity,
                                EventType     = ChangeEventType.Disabled,
                                EmitEvent     = emitDisabled,
                                IsNowEnabled  = 0
                            });
                        }
                    }
                }
            }
        }
    }

    [BurstCompile]
    internal struct BatchWildcardEnableableParallelCleanupJob<T> : IJob
        where T : unmanaged, IComponentData, IEnableableComponent
    {
        [NativeDisableContainerSafetyRestriction] public NativeArray<ObserverBatchData<T>> Observers;
        [ReadOnly] public NativeParallelHashMap<Entity, byte> SeenEntities;
        public NativeQueue<WildcardEnableableChunkRecord<T>> Records;
        public uint GlobalSystemVersion;

        public void Execute()
        {
            while (Records.TryDequeue(out var rec))
            {
                var obs = Observers[rec.ObserverIndex];

                switch (rec.EventType)
                {
                    case ChangeEventType.Created:
                        obs.State.TryAdd(rec.Entity, new ObserverEntityState<T>
                        {
                            PreviousValue = rec.NewValue,
                            Exists        = 1,
                            WasEnabled    = rec.IsNowEnabled
                        });
                        if (rec.EmitEvent != 0)
                            obs.Events.Enqueue(new ChangeEvent<T>
                            {
                                Entity        = rec.Entity,
                                NewValue      = rec.NewValue,
                                Type          = ChangeEventType.Created,
                                SystemVersion = GlobalSystemVersion
                            });
                        break;

                    case ChangeEventType.Changed:
                        if (obs.State.TryGetValue(rec.Entity, out var st))
                        {
                            st.PreviousValue  = rec.NewValue;
                            obs.State[rec.Entity] = st;
                        }
                        if (rec.EmitEvent != 0)
                            obs.Events.Enqueue(new ChangeEvent<T>
                            {
                                Entity        = rec.Entity,
                                PreviousValue = rec.PreviousValue,
                                NewValue      = rec.NewValue,
                                Type          = ChangeEventType.Changed,
                                SystemVersion = GlobalSystemVersion
                            });
                        break;

                    case ChangeEventType.Enabled:
                    case ChangeEventType.Disabled:
                        if (obs.State.TryGetValue(rec.Entity, out var st2))
                        {
                            st2.WasEnabled    = rec.IsNowEnabled;
                            obs.State[rec.Entity] = st2;
                        }
                        if (rec.EmitEvent != 0)
                            obs.Events.Enqueue(new ChangeEvent<T>
                            {
                                Entity        = rec.Entity,
                                PreviousValue = rec.PreviousValue,
                                NewValue      = rec.NewValue,
                                Type          = rec.EventType,
                                SystemVersion = GlobalSystemVersion
                            });
                        break;
                }
            }
            
            var toRemove = new NativeList<Entity>(Allocator.Temp);
            for (int o = 0; o < Observers.Length; o++)
            {
                var obs = Observers[o];
                toRemove.Clear();

                var en = obs.State.GetEnumerator();
                while (en.MoveNext())
                    if (!SeenEntities.ContainsKey(en.Current.Key))
                        toRemove.Add(en.Current.Key);

                for (int k = 0; k < toRemove.Length; k++)
                {
                    var entity = toRemove[k];
                    if (obs.Config.TrackEntityLifecycle)
                    {
                        if (EventCapacityUtility.TryReserveSlot(obs.EventCounter, obs.MaxWriteEvents))
                        {
                            obs.Events.Enqueue(new ChangeEvent<T>
                            {
                                Entity        = entity,
                                PreviousValue = obs.State[entity].PreviousValue,
                                NewValue      = default,
                                Type          = ChangeEventType.Destroyed,
                                SystemVersion = GlobalSystemVersion
                            });
                        }
                    }
                    obs.State.Remove(entity);
                }
            }
            toRemove.Dispose();
        }
    }
    
    internal struct SpecificEnableableBatchEntry<T> where T : unmanaged, IComponentData, IEnableableComponent
    {
        public ObserverConfig Config;
        public T              PreviousValue;
        public byte           EntityExisted;
        public byte           WasEnabled;
    }

    [BurstCompile]
    internal struct BatchSpecificEnableableJob<T> : IJobParallelFor
        where T : unmanaged, IComponentData, IEnableableComponent
    {
        [ReadOnly] public NativeArray<Entity> Entities;
        [NativeDisableParallelForRestriction] public NativeArray<SpecificEnableableBatchEntry<T>> Entries;
        [ReadOnly] public ComponentLookup<T> Lookup;
        public NativeStream.Writer EventStream;
        public uint GlobalSystemVersion;

        public unsafe void Execute(int index)
        {
            EventStream.BeginForEachIndex(index);

            var entity  = Entities[index];
            var entry   = Entries[index];
            bool updated = false;

            if (Lookup.HasComponent(entity))
            {
                var current   = Lookup[entity];
                bool isEnabled = Lookup.IsComponentEnabled(entity);

                if (entry.EntityExisted != 0)
                {
                    bool valueChanged = entry.Config.ChangeDetection == ChangeDetectionMode.ChangeFilterOnly
                        || UnsafeUtility.MemCmp(
                            UnsafeUtility.AddressOf(ref current),
                            UnsafeUtility.AddressOf(ref entry.PreviousValue),
                            UnsafeUtility.SizeOf<T>()) != 0;
                    bool enableChanged = isEnabled != (entry.WasEnabled != 0);

                    if (valueChanged)
                    {
                        EventStream.Write(new ChangeEvent<T>
                        {
                            Entity = entity, PreviousValue = entry.PreviousValue,
                            NewValue = current, Type = ChangeEventType.Changed,
                            SystemVersion = GlobalSystemVersion
                        });
                        entry.PreviousValue = current;
                        updated = true;
                    }
                    if (enableChanged)
                    {
                        EventStream.Write(new ChangeEvent<T>
                        {
                            Entity = entity,
                            PreviousValue = isEnabled ? default : entry.PreviousValue,
                            NewValue      = isEnabled ? current : default,
                            Type          = isEnabled ? ChangeEventType.Enabled : ChangeEventType.Disabled,
                            SystemVersion = GlobalSystemVersion
                        });
                        entry.WasEnabled = (byte)(isEnabled ? 1 : 0);
                        updated = true;
                    }
                }
                else
                {
                    if (entry.Config.TrackEntityLifecycle)
                        EventStream.Write(new ChangeEvent<T>
                        {
                            Entity = entity, PreviousValue = default, NewValue = current,
                            Type = ChangeEventType.Created, SystemVersion = GlobalSystemVersion
                        });
                    if (!isEnabled)
                        EventStream.Write(new ChangeEvent<T>
                        {
                            Entity = entity, PreviousValue = default, NewValue = default,
                            Type = ChangeEventType.Disabled, SystemVersion = GlobalSystemVersion
                        });

                    entry.PreviousValue = current;
                    entry.EntityExisted = 1;
                    entry.WasEnabled    = (byte)(isEnabled ? 1 : 0);
                    updated = true;
                }
            }
            else if (entry.EntityExisted != 0)
            {
                if (entry.Config.TrackEntityLifecycle)
                    EventStream.Write(new ChangeEvent<T>
                    {
                        Entity = entity, PreviousValue = entry.PreviousValue, NewValue = default,
                        Type = ChangeEventType.Destroyed, SystemVersion = GlobalSystemVersion
                    });
                entry.EntityExisted = 0;
                updated = true;
            }

            if (updated) Entries[index] = entry;
            EventStream.EndForEachIndex();
        }
    }
}