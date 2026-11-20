# `ChronoStateVB` - Game State Management Toolkit for VB.NET

`ChronoStateVB` is a game state management toolkit tailored for VB.NET, offering **parallel background computation** with double buffering, **event aggregation**, a simple game state machine, and **rewind/undo functionality** with state checkpointing.

Built specifically for VB.NET game development, this library integrates seamlessly with popular frameworks including [MonoGame](https://www.monogame.net/) and DualBrain's [vbPixelGameEngine](https://github.com/DualBrain/vbPixelGameEngine), as well as other custom VB.NET game projects.

## Features

- **BackgroundComputeAgent** — Run parallel computations on a background thread and exchange completed data buffers with the consumer
- **EventAggregator** — Publish typed events to strong, weak, or one-time subscriptions
- **GameStateMachine** — Manage transitions between game states
- **GameRewindSystem** — Thread-safe singleton that executes operations in batches and rewinds them in reverse order
- **IRewindable / RewindReason** — Interface and enum for implementing rewindable game operations with categorized reasons

## Requirements

- [.NET SDK 10.0+](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)
- VB.NET development tools

## Installation

### NuGet

```bash
dotnet add package ChronoStateVB
```

### Manual

Clone the repository and add the `.vb` source files directly to your project, or reference the compiled `ChronoStateVB.dll`.

## Usage

### `BackgroundComputeAgent`

Run a data array computation in parallel on a background thread, and consume the results on the main thread without stalling either side.

```vb
' Define a value type for the computed data
Private Structure ParticleState
    Dim X As Single
    Dim Y As Single
    Dim Velocity As Single
End Structure

Private _agent As BackgroundComputeAgent(Of ParticleState)

' During `Initialize` phase:
_agent = New BackgroundComputeAgent(Of ParticleState)(
    dataLength:=1024,
    computeFunc:=Function(i)
                     ' Compute particle i — runs on a background thread
                     Dim rng As Single = CSng(Random.Shared.NextDouble())
                     Return New ParticleState With {
                         .X = i * 0.5F,
                         .Y = rng * 100.0F,
                         .Velocity = rng * 2.0F
                     }
                 End Function,
    onDataReady:=Sub(data)
                     ' Called on the main thread when new data is available
                     ' e.g., update vertex buffers, trigger rendering
                 End Sub,
    targetIntervalMs:=33  ' ≈ 30 fps
)
_agent.BeginCompute()

' During `Update` phase (main thread):
_agent.TrySwapBuffer()  ' Returns True if a buffer swap occurred

' Access the latest data at any time:
Dim currentData = _agent.CurrentBufferData
' Treat the returned array as read-only and do not retain it across buffer swaps.

' During UnloadContent or shutdown:
_agent.Dispose()
```

**How it works:**

1. The background thread runs `Parallel.For` over all indices, writing results into the background buffer
2. When a computation cycle completes, it marks its buffer as ready and waits until the consumer accepts it before starting another cycle
3. The consumer calls `TrySwapBuffer()` — if a buffer is ready, the two buffer pointers are exchanged and the `onDataReady` callback fires
4. The producer and consumer coordinate buffer ownership with atomic state changes; the producer never writes into a buffer while it is being swapped

`EndCompute()` permanently stops this agent; create a new instance to resume computation. `CurrentBufferData` exposes the underlying array, so consumers must treat it as read-only and use it only until the next successful buffer swap.

### `GameRewindSystem`

Register operations that can be undone, execute them in batch, and rewind all executed operations in reverse order when needed.

```vb
' Define your save data type
Private Structure PlayerCheckpoint
    Dim PositionX As Single
    Dim PositionY As Single
    Dim Health As Integer
End Structure

' Implement IRewindable(Of T)
Public Class MoveAction
    Implements IRewindable(Of PlayerCheckpoint)

    Public Property Checkpoint As PlayerCheckpoint Implements IRewindable(Of PlayerCheckpoint).Checkpoint

    Private ReadOnly _player As Player

    Public Sub New(player As Player)
        _player = player
        ' Save checkpoint before execution
        Checkpoint = New PlayerCheckpoint With {
            .PositionX = player.X,
            .PositionY = player.Y,
            .Health = player.Health
        }
    End Sub

    Public Sub Execute() Implements IRewindable(Of PlayerCheckpoint).Execute
        ' Advance the game state
        _player.MoveTo(_player.TargetX, _player.TargetY)
    End Sub

    Public Sub Rewind(reason As RewindReason, message As String) Implements IRewindable(Of PlayerCheckpoint).Rewind
        ' Restore from checkpoint
        _player.X = Checkpoint.PositionX
        _player.Y = Checkpoint.PositionY
        _player.Health = Checkpoint.Health
    End Sub
End Class

' Usage in game flow:
Dim rewindSystem = GameRewindSystem(Of PlayerCheckpoint).Instance

' Register operations before execution
rewindSystem.RegisterRewindable(New MoveAction(player1))
rewindSystem.RegisterRewindable(New MoveAction(player2))

' Execute all pending operations in batch
rewindSystem.ExecuteBatch(Sub(msg) Debug.WriteLine(msg))

' Later, when the player dies:
rewindSystem.TriggerRewind(RewindReason.PlayerDeath, "Player fell into lava")

' Or when the player presses undo:
rewindSystem.TriggerRewind(RewindReason.PlayerUndo)

' When a level ends and history is no longer needed:
rewindSystem.ClearExecutedHistory()
```

**How it works:**

1. Register `IRewindable(Of T)` operations before execution
2. `ExecuteBatch` runs all pending operations and accumulates them in history (multiple batches accumulate)
3. `TriggerRewind` rewinds all successfully executed operations in reverse order, then clears history
4. Failed operations (exceptions during `Execute`) are omitted from history and skipped during rewind
5. The `RewindRequested` event fires before any rewind, allowing subscribers to react

### `RewindReason` Enum

| Member | Value | Description |
|---|---|---|
| `Custom` | 0 | Custom rewind scenario |
| `PlayerDeath` | 1 | Player character death |
| `PlayerUndo` | 2 | Player-initiated undo operation |
| `LevelReset` | 3 | Level reset or restart |
| `GameExiting` | 4 | Game exiting or shutdown |

## API Reference

### `BackgroundComputeAgent(Of T As Structure)`

| Member | Description |
|---|---|
| `New(dataLength, computeFunc, onDataReady, targetIntervalMs)` | Constructor. `targetIntervalMs` defaults to 33 (≈ 30 fps) |
| `BeginCompute()` | Starts the background computation loop |
| `EndCompute()` | Stops the background task; the instance cannot be restarted |
| `WaitForStop(timeoutMs)` | Waits for the background task to fully stop (default 3000 ms) |
| `TrySwapBuffer() As Boolean` | Checks for new data and swaps buffers if available |
| `TrySwap() As Boolean` | Obsolete alias for `TrySwapBuffer()` |
| `CurrentBufferData As T()` | Gets the current buffer; treat it as read-only and do not retain it across swaps |
| `Dispose()` | Stops computation and releases resources |

### `EventAggregator`

| Member | Description |
|---|---|
| `Subscribe(Of T)(handler)` | Adds a strong subscription |
| `SubscribeWeak(Of T)(handler)` | Adds a weak subscription; retain the delegate while it should remain active |
| `SubscribeOnce(Of T)(handler)` | Invokes the handler at most once, even with concurrent publishes |
| `Publish(Of T)(message)` | Publishes synchronously to a snapshot of current subscribers |
| `PublishAsync(Of T)(message, ct)` | Publishes on the thread pool |
| `ClearHandler(Of T)()` | Clears subscriptions for the specified event type |
| `ClearAllHandlers()` | Clears all subscriptions |

### `GameStateMachine`

| Member | Description |
|---|---|
| `New(initialState)` | Creates a machine with a non-null initial state |
| `CurrentState` | Gets the current state |
| `TriggerStateChange()` | Enters the current state, then advances to its non-null `NextState` |

### `GameRewindSystem(Of T)`

| Member | Description |
|---|---|
| `Instance` | Thread-safe singleton instance |
| `RegisterRewindable(rewindable)` | Registers a rewindable operation for execution |
| `UnregisterRewindable(rewindable)` | Removes a previously registered operation |
| `ExecuteBatch(logAction)` | Executes all pending operations and accumulates history |
| `TriggerRewind(reason, message, logAction)` | Rewinds all executed operations in reverse order |
| `PendingRewindableCount As Integer` | Number of pending (not yet executed) operations |
| `ExecutedCount As Integer` | Number of successfully executed items in history |
| `ClearRewindables()` | Clears all pending operations |
| `ClearExecutedHistory()` | Clears execution history (prevents rewinding cleared items) |
| `RewindRequested` | Event raised when a rewind is triggered |

### `IRewindable(Of T)`

| Member | Description |
|---|---|
| `Checkpoint As T` | State snapshot saved before execution |
| `Execute()` | Execute the operation to advance the game |
| `Rewind(reason, message)` | Rewind to the checkpoint state |

## License

[BSD 3-Clause](LICENSE)