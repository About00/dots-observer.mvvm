# DotsObserver.MVVM

[Russian version](README.ru.md)

## Contents

- [From the author](#from-the-author)
- [What is this](#what-is-this)
- [Installation and requirements](#installation-and-requirements)
  - [Scripting Define Symbols](#scripting-define-symbols)
  - [Links](#links)
- [Quick start](#quick-start)
- [Architecture](#architecture)
  - [MVVM data flow](#mvvm-data-flow)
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

## From the author

The **DotsObserver.MVVM** library and this documentation were entirely generated with AI.
The project has undergone comprehensive testing: together with the **DotsObserver** package, a total of **161 unit tests** (NUnit + Unity Test Framework) have been implemented and passed, covering the core, MVVM layer, and integration scenarios.

---

## What is this

**DotsObserver.MVVM** is an MVVM wrapper over `DotsObserver` that provides infrastructure for binding the ECS world to the Unity UI layer via the Model-View-ViewModel pattern.

Key features:
- **`DotsViewModel`** — base ViewModel class with automatic `INotifyPropertyChanged`.
- **`ComponentProperty<T>`** — reactive property that syncs with an ECS component.
- **`DotsBinding`** — two-way binding of arbitrary component fields to C# properties.
- **`PresentationEntityScope`** / **`PresentationBufferScope`** — managed wrappers with C# events, working through `SystemBase` and `ObserverPresentationSystem`.
- **Automatic flush** — a single `SystemBase` in `PresentationSystemGroup` synchronizes all scopes without manual calls.

---

## Installation and requirements

- **Unity**: 2022.3 LTS or newer.
- **Entities**: 1.0.x (DOTS / Unity ECS).
- **Dependency**: `DotsObserver` (core) package.

### Scripting Define Symbols

| Symbol | Description |
|--------|-------------|
| `DOTS_OBSERVER_MANUAL_FLUSH` | Disables automatic `UpdateAndFlush` in `ObserverPresentationSystem`. Scopes must be updated manually via `Update()` + `Flush()`. |

### Links

- **[DotsObserver](https://github.com/About00/dots-observer)** — core library: `EntityObserver`, `BufferObserver`, `EntityScope`, and low-level API.
- **[DotsObserver.Tests](https://github.com/About00/dots-observer.tests)** — a set of unit tests for the **DotsObserver** and **DotsObserver.MVVM** libraries.

---

## Quick start

```csharp
using DotsObserver.MVVM;
using Unity.Entities;

public class HealthViewModel : DotsViewModel
{
    public ComponentProperty<Health> Health { get; private set; }
    public int Hp => Health.Value.Value;

    protected override void OnInitialize()
    {
        var entity = /* get Entity from ECS */;
        Health = CreateProperty<Health>(entity, nameof(Health));
    }
}

// === Usage in View ===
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

---

## Architecture

### MVVM data flow

```mermaid
flowchart TB
    subgraph ECS ["ECS World"]
        E[Entity + Health]
    end

    subgraph MVVM ["DotsObserver.MVVM"]
        PS[ObserverPresentationSystem]
        PES[PresentationEntityScope<Health>]
        VM[DotsViewModel]
        CP[ComponentProperty<Health>]
        BD[DotsBinding]
    end

    subgraph UI ["UI Layer"]
        V[View / uGUI / UIToolkit]
    end

    E -->|SystemBase.Update| PS
    PS -->|UpdateAndFlush| PES
    PES -->|OnChanged| CP
    CP -->|RaisePropertyChanged| VM
    VM -->|INotifyPropertyChanged| V
    V -->|DotsBinding| VM
    VM -->|Setter| BD
    BD -->|EntityManager.SetComponentData| E
```

### ObserverPresentationSystem

```mermaid
flowchart LR
    A[PresentationSystemGroup] -->|OnUpdate| B[ObserverPresentationSystem]
    B -->|foreach| C[PresentationEntityScope<T>]
    B -->|foreach| D[PresentationBufferScope<T>]
    C -->|UpdateAndFlush| E[EntityObserver<T>]
    D -->|UpdateAndFlush| F[BufferObserver<T>]

    style B fill:#7FFFD4,stroke:#000,stroke-width:2px
    style C fill:#f9f,stroke:#333,stroke-width:2px
    style D fill:#f9f,stroke:#333,stroke-width:2px
```

---

## API

### DotsViewModel

Base class for all ViewModels working with ECS.

| Method | Description |
|--------|-------------|
| `Initialize(World)` | Binds to an ECS world. Only once. |
| `Watch<T>(Entity)` | Creates `PresentationEntityScope<T>` for arbitrary logic. |
| `CreateProperty<T>(Entity, string)` | Creates `ComponentProperty<T>` with auto-update. |
| `BindProperty<T, TProp>(...)` | Two-way binding of a field to a C# property. |
| `RaisePropertyChanged(string)` | Forced `PropertyChanged` invocation. |
| `Dispose()` | Releases all scopes and bindings. |

### ComponentProperty&lt;T&gt;

Reactive wrapper over a component.

```csharp
var prop = new ComponentProperty<Health>(this, entity, "Health", world);
// prop.Value — current value
// prop.ValueRef — ref readonly access
// Automatically raises PropertyChanged when changed in ECS
```

### DotsBinding

Two-way binding without inheriting from `DotsViewModel`.

```csharp
IDisposable binding = DotsBinding.Bind<Health, int>(
    entity: player,
    world: World,
    getter: () => _hp,
    setter: v => _hp = v,
    propertyName: "HP",
    selector: h => h.Value,
    onPropertyChanged: RaisePropertyChanged,
    comparer: EqualityComparer<int>.Default);
binding.Dispose(); // unbind
```

### PresentationEntityScope and PresentationBufferScope

Managed wrappers, analogous to `EntityScope` / `BufferScope` from Core, but working through `SystemBase` and `ObserverPresentationSystem`.

```csharp
var scope = PresentationEntityScope<Health>.Create(World, entity, config);
scope.OnCreated += (e, v) => { };
scope.OnChanged += (e, p, c) => { };
scope.OnDestroyed += (e, l) => { };
```

### PresentationEntityScopeBuilder and PresentationEntityScopeGroup

```csharp
using var builder = new PresentationEntityScopeBuilder(World, config);
builder.Watch<Health>(entity, onChange: (e, p, c) => { });
builder.WatchBuffer<InventoryItem>(entity, onChanged: e => { });
var group = builder.Build(); // PresentationEntityScopeGroup
group.Dispose();
```

### ObserverPresentationSystem

A single `SystemBase` in `PresentationSystemGroup` through which all MVVM scopes are synchronized with ECS.

```csharp
// Get or create
var sys = ObserverPresentationSystem.GetOrCreate(world);
// Automatically called in PresentationSystemGroup
```

### API Cheatsheet

```csharp
// === DotsViewModel ===
public class MyVM : DotsViewModel
{
    public ComponentProperty<Health> Health { get; private set; }
    protected override void OnInitialize()
    {
        Health = CreateProperty<Health>(entity, nameof(Health));
    }
}

// === DotsBinding ===
var binding = DotsBinding.Bind<Health, int>(
    entity, World,
    () => hp, v => hp = v,
    "HP", h => h.Value,
    NotifyPropertyChanged);

// === PresentationEntityScope ===
var scope = PresentationEntityScope<Health>.Create(World, entity, config);
scope.OnChanged += (e, p, c) => { };

// === Builder ===
using var builder = new PresentationEntityScopeBuilder(World, ObserverConfig.Default);
builder.Watch<Health>(entity);
builder.WatchBuffer<InventoryItem>(entity);
var group = builder.Build();

// === PresentationSystem ===
var sys = ObserverPresentationSystem.GetOrCreate(World);
// sys.Update() is called automatically in PresentationSystemGroup
```

---

## License

MIT License. See `LICENSE` file for details.
