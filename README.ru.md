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
  - [Батчевая архитектура](#батчевая-архитектура)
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
Проект прошёл комплексное тестирование: суммарно с пакетом **DotsObserver** реализовано и успешно пройдено **199 unit-тестов** (NUnit + Unity Test Framework), покрывающий ядро, MVVM-слой и интеграционные сценарии.

---

## Что это такое

**DotsObserver.MVVM** — MVVM-обёртка над `DotsObserver`, предоставляющая инфраструктуру для связывания ECS-мира с UI-слоем Unity через паттерн Model-View-ViewModel.

Основные возможности:
- **`DotsViewModel`** — базовый класс ViewModel с автоматическим `INotifyPropertyChanged` (через `ViewModel`-базу с кэшированием `PropertyChangedEventArgs`).
- **`ComponentProperty<T>`** — реактивное свойство, синхронизирующееся с ECS-компонентом.
- **`DotsBinding`** — двусторонняя привязка произвольных полей компонента к C#-свойствам.
- **Батчевая архитектура**: все scope'ы одного типа компонента обрабатываются единым параллельным Job'ом через `BatchRegistry`.
- **`PresentationEntityScope`** / **`PresentationBufferScope`** — managed обёртки с C#-событиями. В режиме `BurstJob` автоматически группируются в batch; в режиме `MainThread` работают как fallback-scope'ы.
- **Wildcard-режим**: `CreateWildcard` для наблюдения за всеми entity с данным компонентом.
- **Кастомный `EntityQuery`**: передать собственный фильтрованный запрос при создании scope'а.
- **Enable/Disable** scope'ов и групп.
- **Автоматический flush** — `ObserverPresentationSystem` в `PresentationSystemGroup` синхронизирует все scope'ы без ручного вызова.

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

| Сценарий использования                                                                    | Complete за кадр        | Примечание                                                                                                                                                                                           |
| ----------------------------------------------------------------------------------------- | ----------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **MVVM через `ObserverPresentationSystem`** (рекомендуемый)                               | **1** (централизованно) | Все batch-джобы объединяются в один `JobHandle` и завершаются единым `Complete()` в `OnUpdate`. Fallback-скопы делают дополнительные вызовы, но на уже завершённую `Dependency` (практически no-op). |
| **`EntityScope<T>.UpdateAndFlush()`** или **`BufferScope<T>.UpdateAndFlush()`** (ISystem) | **2 × N**               | `Update()` делает `Complete()` перед очисткой очереди, `Flush()` делает второй `Complete()` перед чтением событий. N — количество scope'ов.                                                          |
| **`EntityObserver<T>.Update()`** / **`BufferObserver<T>.Update()`** (низкоуровневый)      | **1 × N**               | Один `Complete()` на каждый observer в начале `Update()`.                                                                                                                                            |
| **`EntityObserver<T>.UpdateAndFlush()`**                                                  | **2 × N**               | Как и у scope'ов: один в `Update()`, второй перед `FlushEvents()`.  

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

### Батчевая архитектура

Все `PresentationEntityScope<T>` одного типа `T` группируются в `BatchRegistry` и обрабатываются единым параллельным `IJobChunk` за один проход по чанкам. Это значительно снижает overhead при большом количестве scope'ов одного типа.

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

Scope автоматически попадает в batch при `ExecutionMode = BurstJob`. При `ExecutionMode = MainThread` или кастомном `EntityQuery` scope регистрируется как fallback и обновляется последовательно.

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

Базовый класс для всех ViewModel'ов, работающих с ECS. Наследует `ViewModel` (реализует `INotifyPropertyChanged` с кэшированием `PropertyChangedEventArgs`).

| Метод | Описание |
|-------|----------|
| `Initialize(World)` | Привязка к ECS-миру. Только один раз. |
| `Watch<T>(Entity)` | Создаёт `PresentationEntityScope<T>` для произвольной логики. |
| `CreateProperty<T>(Entity, string)` | Создаёт `ComponentProperty<T>` с автообновлением. |
| `BindProperty<T, TProp>(...)` | Двусторонний биндинг поля к C#-свойству. |
| `RaisePropertyChanged(string)` | Принудительный вызов `PropertyChanged`. |
| `Dispose()` | Освобождает все scope'ы и binding'и. |

### ComponentProperty&lt;T&gt;

Реактивная обёртка над компонентом. Использует `UnsafeUtility.MemCmp` для быстрого сравнения без GC.

```csharp
var prop = new ComponentProperty<Health>(this, entity, "Health", world);
// prop.Value     — текущее значение (T)
// prop.ValueRef  — ref readonly доступ (без копии)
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
    comparer: EqualityComparer<int>.Default); // необязателен
binding.Dispose(); // отвязка
```

### PresentationEntityScope и PresentationBufferScope

Managed обёртки с C#-событиями. В режиме `BurstJob` участвуют в батчевой обработке; в режиме `MainThread` или с кастомным запросом — работают как fallback.

```csharp
// Конкретная entity
var scope = PresentationEntityScope<Health>.Create(World, entity, config);

// Wildcard: все entity с компонентом
var scope = PresentationEntityScope<Health>.CreateWildcard(World, config);

// С кастомным EntityQuery (всегда fallback)
var scope = PresentationEntityScope<Health>.Create(World, customQuery, config, entity);

scope.OnCreated  += (e, v) => { };
scope.OnChanged  += (e, p, c) => { };
scope.OnDestroyed += (e, l) => { };
scope.OnEnabled  += (e, v) => { };
scope.OnDisabled += (e, l) => { };

scope.Enable();   // возобновить наблюдение
scope.Disable();  // приостановить без уничтожения
scope.Dispose();
```

Для буферов аналогично:

```csharp
var bScope = PresentationBufferScope<InventoryItem>.Create(World, entity, config);
var bWild  = PresentationBufferScope<InventoryItem>.CreateWildcard(World, config);
bScope.OnBufferCreated   += e => { };
bScope.OnBufferChanged   += e => { };
bScope.OnBufferDestroyed += e => { };
```

### PresentationEntityScopeBuilder и PresentationEntityScopeGroup

Builder поддерживает inline-подписку на события прямо при создании scope'а:

```csharp
using var builder = new PresentationEntityScopeBuilder(World, config);

// Конкретная entity с inline-callback'ами
builder.Watch<Health>(entity,
    onChange:    (e, p, c) => Debug.Log($"HP changed: {c.Value}"),
    onCreated:   (e, v)    => Debug.Log("Spawned"),
    onDestroyed: (e, l)    => Debug.Log("Dead"),
    onEnabled:   (e, v)    => Debug.Log("Enabled"),
    onDisabled:  (e, l)    => Debug.Log("Disabled"));

// Wildcard: все entity с компонентом
builder.WatchAll<Mana>(
    onChange: (e, p, c) => { });

// С кастомным EntityQuery
builder.Watch<Health>(customQuery,
    onChange: (e, p, c) => { },
    watchedEntity: specificEntity);

// Буфер
builder.WatchBuffer<InventoryItem>(entity,
    onChanged: e => { });

var group = builder.Build(); // PresentationEntityScopeGroup

// Управление группой
group.EnableAll();
group.DisableAll();
group.Dispose();
```

> **Примечание**: `PresentationEntityScopeGroup` является контейнером для Dispose. Обновление и flush всех scope'ов происходит автоматически в `ObserverPresentationSystem` — вручную вызывать не нужно.

### ObserverPresentationSystem

Единственная `SystemBase` в `PresentationSystemGroup`. Автоматически обрабатывает все батчи и fallback-scope'ы каждый кадр.

```csharp
// Получение или создание (обычно не нужно вызывать вручную)
var sys = ObserverPresentationSystem.GetOrCreate(world);
// Вызывается автоматически в PresentationSystemGroup
```

Порядок обработки за кадр:
1. Планирование Job'ов для всех component batch'ей (`BatchRegistry`).
2. Планирование Job'ов для всех buffer batch'ей.
3. Планирование Job'ов для fallback-scope'ов (MainThread / custom query).
4. `CombineDependencies` → `Complete()`.
5. Flush всех batch'ей и fallback-scope'ов на main thread.

### API Cheatsheet

```csharp
// === DotsViewModel ===
public class MyVM : DotsViewModel
{
    public ComponentProperty<Health> Health { get; private set; }
    protected override void OnInitialize()
    {
        Health = CreateProperty<Health>(entity, nameof(Health));

        // Произвольный scope
        var scope = Watch<Mana>(entity);
        scope.OnChanged += (e, p, c) => { };

        // Двусторонний биндинг
        BindProperty<Armor, int>(entity,
            getter:   () => _armor,
            setter:   v  => _armor = v,
            name:     "Armor",
            selector: a  => a.Value);
    }
}

// === DotsBinding (без ViewModel) ===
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

// === PresentationEntityScope c custom query (fallback) ===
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
// sys.OnUpdate() вызывается автоматически в PresentationSystemGroup
```

---

## Лицензия

MIT License. Подробности см. в файле `LICENSE`.
