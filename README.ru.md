# DotsObserver.MVVM

[English version](README.md)

## Содержание

- [От автора](#от-автора)
- [Что это такое](#что-это-такое)
- [Установка и требования](#установка-и-требования)
  - [Scripting Define Symbols](#scripting-define-symbols)
  - [Ссылки](#ссылки)
- [Быстрый старт](#быстрый-старт)
- [Архитектура](#архитектура)
  - [MVVM-поток данных](#mvvm-поток-данных)
  - [ObserverPresentationSystem](#observerpresentationsystem)
- [API](#api)
  - [DotsViewModel](#dotsviewmodel)
  - [ComponentProperty&lt;T&gt;](#componentpropertyt)
  - [DotsBinding](#dotsbinding)
  - [PresentationEntityScope и PresentationBufferScope](#presentationentityscope-и-presentationbufferscope)
  - [PresentationEntityScopeBuilder и PresentationEntityScopeGroup](#presentationentityscopebuilder-и-presentationentityscopegroup)
  - [ObserverPresentationSystem](#observerpresentationsystem-1)
  - [API Cheatsheet](#api-cheatsheet)
- [Лицензия](#лицензия)

---

## От автора

Библиотека **DotsObserver.MVVM** и данная документация полностью сгенерированы с помощью ИИ.  
Проект прошёл комплексное тестирование: суммарно с пакетом **DotsObserver** реализовано и успешно пройдено **161 unit-тест** (NUnit + Unity Test Framework), покрывающий ядро, MVVM-слой и интеграционные сценарии.

---

## Что это такое

**DotsObserver.MVVM** — MVVM-обёртка над `DotsObserver`, предоставляющая инфраструктуру для связывания ECS-мира с UI-слоем Unity через паттерн Model-View-ViewModel.

Основные возможности:
- **`DotsViewModel`** — базовый класс ViewModel с автоматическим `INotifyPropertyChanged`.
- **`ComponentProperty<T>`** — реактивное свойство, синхронизирующееся с ECS-компонентом.
- **`DotsBinding`** — двусторонняя привязка произвольных полей компонента к C#-свойствам.
- **`PresentationEntityScope`** / **`PresentationBufferScope`** — managed обёртки с C#-событиями, работающие через `SystemBase` и `ObserverPresentationSystem`.
- **Автоматический flush** — единственная `SystemBase` в `PresentationSystemGroup` синхронизирует все scope'ы без ручного вызова.

---

## Установка и требования

- **Unity**: 2022.3 LTS или новее.
- **Entities**: 1.0.x (DOTS / Unity ECS).
- **Зависимость**: пакет `DotsObserver` (core).

### Scripting Define Symbols

| Символ | Описание |
|--------|----------|
| `DOTS_OBSERVER_MANUAL_FLUSH` | Отключает автоматический `UpdateAndFlush` в `ObserverPresentationSystem`. Scope'ы необходимо обновлять вручную через `Update()` + `Flush()`. |

### Ссылки

- **[DotsObserver](https://github.com/About00/dots-observer)** — ядро библиотеки: `EntityObserver`, `BufferObserver`, `EntityScope` и низкоуровневый API.
- **[DotsObserver.Tests](https://github.com/About00/dots-observer.tests)** — набор unit-тестов для библиотек **DotsObserver** и **DotsObserver.MVVM**.

---

## Быстрый старт

```csharp
using DotsObserver.MVVM;
using Unity.Entities;

public class HealthViewModel : DotsViewModel
{
    public ComponentProperty<Health> Health { get; private set; }
    public int Hp => Health.Value.Value;

    protected override void OnInitialize()
    {
        var entity = /* получить Entity из ECS */;
        Health = CreateProperty<Health>(entity, nameof(Health));
    }
}

// === Использование во View ===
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

## Архитектура

### MVVM-поток данных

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

Базовый класс для всех ViewModel'ов, работающих с ECS.

| Метод | Описание |
|-------|----------|
| `Initialize(World)` | Привязка к ECS-миру. Только один раз. |
| `Watch<T>(Entity)` | Создаёт `PresentationEntityScope<T>` для произвольной логики. |
| `CreateProperty<T>(Entity, string)` | Создаёт `ComponentProperty<T>` с автообновлением. |
| `BindProperty<T, TProp>(...)` | Двусторонний биндинг поля к C#-свойству. |
| `RaisePropertyChanged(string)` | Принудительный вызов `PropertyChanged`. |
| `Dispose()` | Освобождает все scope'ы и binding'и. |

### ComponentProperty&lt;T&gt;

Реактивная обёртка над компонентом.

```csharp
var prop = new ComponentProperty<Health>(this, entity, "Health", world);
// prop.Value — текущее значение
// prop.ValueRef — ref readonly доступ
// Автоматически вызывает PropertyChanged при изменении в ECS
```

### DotsBinding

Двусторонняя привязка без необходимости наследоваться от `DotsViewModel`.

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
binding.Dispose(); // отвязка
```

### PresentationEntityScope и PresentationBufferScope

Managed обёртки, аналогичные `EntityScope` / `BufferScope` из Core, но работающие через `SystemBase` и `ObserverPresentationSystem`.

```csharp
var scope = PresentationEntityScope<Health>.Create(World, entity, config);
scope.OnCreated += (e, v) => { };
scope.OnChanged += (e, p, c) => { };
scope.OnDestroyed += (e, l) => { };
```

### PresentationEntityScopeBuilder и PresentationEntityScopeGroup

```csharp
using var builder = new PresentationEntityScopeBuilder(World, config);
builder.Watch<Health>(entity, onChange: (e, p, c) => { });
builder.WatchBuffer<InventoryItem>(entity, onChanged: e => { });
var group = builder.Build(); // PresentationEntityScopeGroup
group.Dispose();
```

### ObserverPresentationSystem

Единственная `SystemBase` в `PresentationSystemGroup`, через которую все MVVM scope'ы синхронизируются с ECS.

```csharp
// Получение или создание
var sys = ObserverPresentationSystem.GetOrCreate(world);
// Автоматически вызывается в PresentationSystemGroup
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
// sys.Update() вызывается автоматически в PresentationSystemGroup
```

---

## Лицензия

MIT License. Подробности см. в файле `LICENSE`.
