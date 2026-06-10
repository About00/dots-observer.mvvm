# DotsObserver.MVVM

[Russian version](README.ru.md)

## Table of Contents

- [From the Author](#from-the-author)
- [What Is This](#what-is-this)
- [Installation and Requirements](#installation-and-requirements)
  - [Scripting Define Symbols](#scripting-define-symbols)
  - [Links](#links)
- [Quick Start](#quick-start)
- [Architecture](#architecture)
  - [MVVM Data Flow](#mvvm-data-flow)
  - [Batch Architecture](#batch-architecture)
  - [ObserverPresentationSystem](#observerpresentationsystem)
- [API](#api)
  - [DotsViewModel](#dotsviewmodel)
  - [ComponentProperty&lt;T&gt;](#componentpropertyt)
  - [DotsBinding](#dotsbinding)
  - [PresentationEntityScope and PresentationBufferScope](#presentationentityscope-and-presentationbufferscope)
  - [PresentationEntityScopeBuilder and PresentationEntityScopeGroup](#presentationentityscopebuilder-and-presentationentityscopegroup)
  - [ObserverPresentationSystem](#observerpresentationsystem-1)
  - [API Cheatsheet](#api-cheatsheet)
- [License](#license)

---

## From the Author

The **DotsObserver.MVVM** library and this documentation were fully generated using AI.  
The project has undergone comprehensive testing: together with the **DotsObserver** package, **199 unit tests** (NUnit + Unity Test Framework) have been implemented and successfully passed, covering the core, the MVVM layer, and integration scenarios.

---

## What Is This

**DotsObserver.MVVM** is an MVVM wrapper around `DotsObserver`, providing infrastructure for binding an ECS world to Unity's UI layer via the Model-View-ViewModel pattern.

Key features:
- **`DotsViewModel`** — base ViewModel class with automatic `INotifyPropertyChanged` (via a `ViewModel` base that caches `PropertyChangedEventArgs`).
- **`ComponentProperty<T>`** — a reactive property that synchronizes with an ECS component.
- **`DotsBinding`** — two-way binding of arbitrary component fields to C# properties.
- **Batch architecture**: all scopes of the same component type are processed by a single parallel Job via `BatchRegistry`.
- **`PresentationEntityScope`** / **`PresentationBufferScope`** — managed wrappers with C# events. In `BurstJob` mode they are automatically grouped into a batch; in `MainThread` mode they act as fallback scopes.
- **Wildcard mode**: `CreateWildcard` to observe all entities that have a given component.
- **Custom `EntityQuery`**: pass your own filtered query when creating a scope.
- **Enable/Disable** scopes and groups.
- **Automatic flush** — `ObserverPresentationSystem` in `PresentationSystemGroup` synchronizes all scopes without any manual calls.

---

## Installation and Requirements

- **Unity**: 2022.3 LTS or newer.
- **Entities**: 1.0.x (DOTS / Unity ECS).
- **Dependency**: the `DotsObserver` package (core).

### Scripting Define Symbols

| Symbol | Description |
|--------|-------------|
| `DOTS_OBSERVER_MANUAL_FLUSH` | Disables the automatic `UpdateAndFlush` in `ObserverPresentationSystem`. Scopes must be updated manually via `Update()` + `Flush()`. |

### Links

- **[DotsObserver](https://github.com/About00/dots-observer)** — the library core: `EntityObserver`, `BufferObserver`, `EntityScope`, and the low-level API.
- **[DotsObserver.Tests](https://github.com/About00/dots-observer.tests)** — unit test suite for the **DotsObserver** and **DotsObserver.MVVM** libraries.

---

## Quick Start

```csharp
using DotsObserver.MVVM;
using Unity.Entities;

public class HealthViewModel : DotsViewModel
{
    public ComponentProperty<Health> Health { get; private set; }
    public int Hp => Health.Value.Value;

    protected override void OnInitialize()
    {
        var entity = /* obtain Entity from ECS */;
        Health = CreateProperty<Health>(entity, nameof(Health));
    }
}

// === Usage in the View ===
public class HealthView : MonoBehaviour
{
    [SerializeField] private TextMeshProUGUI _text;
    private HealthViewModel _vm;

    void Start()
    {
        _vm = new HealthViewModel();
        _vm.Initialize(World.DefaultGameObjectInjectionWorld);
        _vm.PropertyChanged += OnPropertyChanged;
        UpdateUI();
    }

    void OnPropertyChanged(object sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(_vm.Health))
            UpdateUI();
    }

    void UpdateUI() => _text.text = $"HP: {_vm.Hp}";

    void OnDestroy() => _vm?.Dispose();
}

public struct Health : IComponentData
{
    public int Value;
}
```

| Usage Scenario                                                                             | Complete calls per frame | Note                                                                                                                                                                                                        |
| ------------------------------------------------------------------------------------------ | ------------------------ | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **MVVM via `ObserverPresentationSystem`** (recommended)                                    | **1** (centralized)      | All batch jobs are merged into one `JobHandle` and completed with a single `Complete()` in `OnUpdate`. Fallback scopes make additional calls, but on an already-completed `Dependency` (practically no-op). |
| **`EntityScope<T>.UpdateAndFlush()`** or **`BufferScope<T>.UpdateAndFlush()`** (ISystem)   | **2 × N**                | `Update()` calls `Complete()` before clearing the queue; `Flush()` calls a second `Complete()` before reading events. N is the number of scopes.                                                           |
| **`EntityObserver<T>.Update()`** / **`BufferObserver<T>.Update()`** (low-level)            | **1 × N**                | One `Complete()` per observer at the start of `Update()`.                                                                                                                                                   |
| **`EntityObserver<T>.UpdateAndFlush()`**                                                   | **2 × N**                | Same as scopes: one in `Update()`, a second before `FlushEvents()`.                                                                                                                                         |

---

## Architecture

### MVVM Data Flow

```mermaid
flowchart TB
    subgraph ECS ["ECS World"]
        E[Entity + Health]
    end

    subgraph MVVM ["DotsObserver.MVVM"]
        PS[ObserverPresentationSystem]
        BR[BatchRegistry]
        PES[PresentationEntityScope<Health>]
        VM[DotsViewModel]
        CP[ComponentProperty<Health>]
        BD[DotsBinding]
    end

    subgraph UI ["UI Layer"]
        V[View / uGUI / UIToolkit]
    end

    E -->|SystemBase.Update| PS
    PS -->|ScheduleUpdate batch| BR
    BR -->|IJobChunk parallel| PES
    PES -->|OnChanged| CP
    CP -->|RaisePropertyChanged| VM
    VM -->|INotifyPropertyChanged| V
    V -->|DotsBinding| VM
    VM -->|Setter| BD
    BD -->|EntityManager.SetComponentData| E
```

### Batch Architecture

All `PresentationEntityScope<T>` instances of the same type `T` are grouped in `BatchRegistry` and processed by a single parallel `IJobChunk` in one pass over the chunks. This significantly reduces overhead when many scopes of the same type exist.

```mermaid
flowchart LR
    subgraph Batch["BatchRegistry (per type T)"]
        W[Wildcard scopes] -->|BatchWildcardParallelJob| JH1[JobHandle]
        S[Specific entity scopes] -->|BatchSpecificJob| JH2[JobHandle]
    end

    subgraph Fallback["Fallback (MainThread / custom query)"]
        F[IPresentationEntityScope] -->|ScheduleUpdate| JH3[JobHandle]
    end

    JH1 --> C[CombineDependencies]
    JH2 --> C
    JH3 --> C
    C --> FL[Flush all]

    style Batch fill:#1e2e28,stroke:#000,stroke-width:2px
    style Fallback fill:#2e232e,stroke:#333,stroke-width:2px
```

A scope is automatically added to the batch when `ExecutionMode = BurstJob`. With `ExecutionMode = MainThread` or a custom `EntityQuery`, the scope is registered as a fallback and updated sequentially.

### ObserverPresentationSystem

```mermaid
flowchart LR
    A[PresentationSystemGroup] -->|OnUpdate| B[ObserverPresentationSystem]
    B -->|foreach component batch| C[IBatchManager<T>]
    B -->|foreach buffer batch| D[ObserverBufferBatchManager<T>]
    B -->|foreach fallback scope| E[IPresentationEntityScope]
    C -->|ScheduleUpdate| F[IJobChunk parallel]
    D -->|ScheduleUpdate| G[IJobChunk]
    E -->|ScheduleUpdate| H[sequential]
    F --> I[CombineDependencies → Complete]
    G --> I
    H --> I
    I --> J[Flush all]

    style B fill:#1e2e28,stroke:#000,stroke-width:2px
    style C fill:#2e232e,stroke:#333,stroke-width:2px
    style D fill:#2e232e,stroke:#333,stroke-width:2px
```

---

## API

### DotsViewModel

Base class for all ViewModels that work with ECS. Inherits from `ViewModel` (implements `INotifyPropertyChanged` with `PropertyChangedEventArgs` caching).

| Method | Description |
|--------|-------------|
| `Initialize(World)` | Bind to the ECS world. Called once. |
| `Watch<T>(Entity)` | Creates a `PresentationEntityScope<T>` for arbitrary logic. |
| `CreateProperty<T>(Entity, string)` | Creates a `ComponentProperty<T>` with auto-update. |
| `BindProperty<T, TProp>(...)` | Two-way binding of a field to a C# property. |
| `RaisePropertyChanged(string)` | Manually fires `PropertyChanged`. |
| `Dispose()` | Releases all scopes and bindings. |

### ComponentProperty&lt;T&gt;

Reactive wrapper around a component. Uses `UnsafeUtility.MemCmp` for fast, GC-free comparison.

```csharp
var prop = new ComponentProperty<Health>(this, entity, "Health", world);
// prop.Value     — current value (T)
// prop.ValueRef  — ref readonly access (no copy)
// Automatically fires PropertyChanged when the ECS component changes
```

### DotsBinding

Two-way binding without requiring inheritance from `DotsViewModel`.

```csharp
IDisposable binding = DotsBinding.Bind<Health, int>(
    entity: player,
    world: World,
    getter: () => _hp,
    setter: v => _hp = v,
    propertyName: "HP",
    selector: h => h.Value,
    onPropertyChanged: RaisePropertyChanged,
    comparer: EqualityComparer<int>.Default); // optional
binding.Dispose(); // unbind
```

### PresentationEntityScope and PresentationBufferScope

Managed wrappers with C# events. In `BurstJob` mode they participate in batch processing; in `MainThread` mode or with a custom query they act as fallback.

```csharp
// Specific entity
var scope = PresentationEntityScope<Health>.Create(World, entity, config);

// Wildcard: all entities with the component
var scope = PresentationEntityScope<Health>.CreateWildcard(World, config);

// With a custom EntityQuery (always fallback)
var scope = PresentationEntityScope<Health>.Create(World, customQuery, config, entity);

scope.OnCreated   += (e, v) => { };
scope.OnChanged   += (e, p, c) => { };
scope.OnDestroyed += (e, l) => { };
scope.OnEnabled   += (e, v) => { };
scope.OnDisabled  += (e, l) => { };

scope.Enable();   // resume observation
scope.Disable();  // pause without destroying
scope.Dispose();
```

Buffers work analogously:

```csharp
var bScope = PresentationBufferScope<InventoryItem>.Create(World, entity, config);
var bWild  = PresentationBufferScope<InventoryItem>.CreateWildcard(World, config);
bScope.OnBufferCreated   += e => { };
bScope.OnBufferChanged   += e => { };
bScope.OnBufferDestroyed += e => { };
```

### PresentationEntityScopeBuilder and PresentationEntityScopeGroup

The builder supports inline event subscription directly when creating a scope:

```csharp
using var builder = new PresentationEntityScopeBuilder(World, config);

// Specific entity with inline callbacks
builder.Watch<Health>(entity,
    onChange:    (e, p, c) => Debug.Log($"HP changed: {c.Value}"),
    onCreated:   (e, v)    => Debug.Log("Spawned"),
    onDestroyed: (e, l)    => Debug.Log("Dead"),
    onEnabled:   (e, v)    => Debug.Log("Enabled"),
    onDisabled:  (e, l)    => Debug.Log("Disabled"));

// Wildcard: all entities with the component
builder.WatchAll<Mana>(
    onChange: (e, p, c) => { });

// With a custom EntityQuery
builder.Watch<Health>(customQuery,
    onChange: (e, p, c) => { },
    watchedEntity: specificEntity);

// Buffer
builder.WatchBuffer<InventoryItem>(entity,
    onChanged: e => { });

var group = builder.Build(); // PresentationEntityScopeGroup

// Group management
group.EnableAll();
group.DisableAll();
group.Dispose();
```

> **Note**: `PresentationEntityScopeGroup` is a container for disposal. Updating and flushing all scopes happens automatically in `ObserverPresentationSystem` — no manual calls needed.

### ObserverPresentationSystem

The only `SystemBase` in `PresentationSystemGroup`. Automatically processes all batches and fallback scopes every frame.

```csharp
// Get or create (usually no need to call manually)
var sys = ObserverPresentationSystem.GetOrCreate(world);
// Called automatically in PresentationSystemGroup
```

Per-frame processing order:
1. Schedule jobs for all component batches (`BatchRegistry`).
2. Schedule jobs for all buffer batches.
3. Schedule jobs for fallback scopes (MainThread / custom query).
4. `CombineDependencies` → `Complete()`.
5. Flush all batches and fallback scopes on the main thread.

### API Cheatsheet

```csharp
// === DotsViewModel ===
public class MyVM : DotsViewModel
{
    public ComponentProperty<Health> Health { get; private set; }
    protected override void OnInitialize()
    {
        Health = CreateProperty<Health>(entity, nameof(Health));

        // Arbitrary scope
        var scope = Watch<Mana>(entity);
        scope.OnChanged += (e, p, c) => { };

        // Two-way binding
        BindProperty<Armor, int>(entity,
            getter:   () => _armor,
            setter:   v  => _armor = v,
            name:     "Armor",
            selector: a  => a.Value);
    }
}

// === DotsBinding (without ViewModel) ===
var binding = DotsBinding.Bind<Health, int>(
    entity, World,
    () => hp, v => hp = v,
    "HP", h => h.Value,
    NotifyPropertyChanged);
binding.Dispose();

// === PresentationEntityScope ===
var scope = PresentationEntityScope<Health>.Create(World, entity, config);
scope.OnChanged += (e, p, c) => { };
scope.Enable();
scope.Disable();
scope.Dispose();

// === PresentationEntityScope wildcard ===
var wild = PresentationEntityScope<Health>.CreateWildcard(World, config);

// === PresentationEntityScope with custom query (fallback) ===
var custom = PresentationEntityScope<Health>.Create(World, myQuery, config);

// === Builder ===
using var builder = new PresentationEntityScopeBuilder(World, ObserverConfig.Default);
builder.Watch<Health>(entity, onChange: (e, p, c) => { });
builder.WatchAll<Mana>(onCreated: (e, v) => { });
builder.WatchBuffer<InventoryItem>(entity, onChanged: e => { });
var group = builder.Build();
group.EnableAll();
group.DisableAll();
group.Dispose();

// === PresentationSystem ===
var sys = ObserverPresentationSystem.GetOrCreate(World);
// sys.OnUpdate() is called automatically in PresentationSystemGroup
```

---

## License

MIT License. See the `LICENSE` file for details.