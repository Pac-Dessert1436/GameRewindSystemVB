Imports System.Collections.Concurrent
Imports System.Threading

''' <summary>
''' Event aggregator for publishing and subscribing to events of any type.
''' </summary>
Public NotInheritable Class EventAggregator
    Implements IDisposable

    Private ReadOnly _handlers As New ConcurrentDictionary(Of Type, HandlerList)
    Private disposedValue As Integer

    Private Function GetOrAddHandlerList(Of T)() As HandlerList
        Return _handlers.GetOrAdd(GetType(T), Function() New HandlerList)
    End Function

    ''' <summary>
    ''' Subscribe to the event aggregator as a strong reference.
    ''' </summary>
    ''' <typeparam name="T">The type of the event handler.</typeparam>
    ''' <param name="handler">The handler to invoke when the event is published.</param>
    ''' <returns>An IDisposable to unsubscribe from the event.</returns>
    Public Function Subscribe(Of T)(handler As Action(Of T)) As IDisposable
        ArgumentNullException.ThrowIfNull(handler)
        Return GetOrAddHandlerList(Of T)().Add(handler, weakReference:=False, once:=False)
    End Function

    ''' <summary>
    ''' Subscribe to the event aggregator as a weak reference.
    ''' </summary>
    ''' <typeparam name="T">The type of the event handler.</typeparam>
    ''' <param name="handler">The handler to invoke when the event is published.</param>
    ''' <returns>An IDisposable to unsubscribe from the event.</returns>
    Public Function SubscribeWeak(Of T)(handler As Action(Of T)) As IDisposable
        ArgumentNullException.ThrowIfNull(handler)
        Return GetOrAddHandlerList(Of T)().Add(handler, weakReference:=True, once:=False)
    End Function

    ''' <summary>
    ''' Subscribe to the event aggregator once.
    ''' </summary>
    ''' <typeparam name="T">The type of the event handler.</typeparam>
    ''' <param name="handler">The handler to invoke when the event is published.</param>
    ''' <returns>An IDisposable to unsubscribe from the event.</returns>
    Public Function SubscribeOnce(Of T)(handler As Action(Of T)) As IDisposable
        ArgumentNullException.ThrowIfNull(handler)
        Return GetOrAddHandlerList(Of T)().Add(handler, weakReference:=False, once:=True)
    End Function

    ''' <summary>
    ''' Publish this aggregated event with the specified message.
    ''' </summary>
    ''' <typeparam name="T">The type of the event handler.</typeparam>
    ''' <param name="message">The event message to publish.</param>
    Public Sub Publish(Of T)(message As T)
        Dim handlerList As HandlerList = Nothing
        If Not _handlers.TryGetValue(GetType(T), handlerList) Then Exit Sub

        For Each entry In handlerList.GetSnapshot()
            Dim handler As [Delegate] = Nothing
            If Not entry.TryGetHandler(handler) Then Continue For

            If entry.Once Then handlerList.Remove(entry)

            Try
                DirectCast(handler, Action(Of T)).Invoke(message)
            Catch ex As Exception When TypeOf ex IsNot ThreadAbortException
                Trace.TraceError($"[EventAggregator] Failure from {GetType(T).Name}: {ex.Message}")
            End Try
        Next entry
    End Sub

    ''' <summary>
    ''' Publish this aggregated event with the specified message asynchronously.
    ''' </summary>
    ''' <typeparam name="T">The type of the event.</typeparam>
    ''' <param name="message">The event message to publish.</param>
    ''' <param name="ct">The cancellation token.</param>
    ''' <returns>A Task that represents the asynchronous operation.</returns>
    Public Async Function PublishAsync(Of T)(message As T, Optional ct As CancellationToken = Nothing) As Task
        Await Task.Run(Sub() Publish(message), ct).ConfigureAwait(False)
    End Function

    ''' <summary>
    ''' Clear all handlers for the specified event type.
    ''' </summary>
    ''' <typeparam name="T">The event type.</typeparam>
    Public Sub ClearHandler(Of T)()
        Dim handlerList As HandlerList = Nothing
        If _handlers.TryRemove(GetType(T), handlerList) Then handlerList.Clear()
    End Sub

    ''' <summary>
    ''' Clear all handlers for all event types.
    ''' </summary>
    Public Sub ClearAllHandlers()
        For Each item In _handlers.Values
            item.Clear()
        Next item
        _handlers.Clear()
    End Sub

    Private Sub Dispose(disposing As Boolean)
        If disposing AndAlso Interlocked.Exchange(disposedValue, 1) = 0 Then
            ClearAllHandlers()
        End If
    End Sub

    ''' <summary>
    ''' Dispose of the event aggregator.
    ''' </summary>
    Public Sub Dispose() Implements IDisposable.Dispose
        Dispose(True)
        GC.SuppressFinalize(Me)
    End Sub

    Private NotInheritable Class HandlerEntry
        Private ReadOnly _handler As [Delegate]
        Private ReadOnly _weakHandler As WeakReference(Of [Delegate])
        Private _invoked As Integer

        Public ReadOnly Property Once As Boolean

        Public Sub New(handler As [Delegate], weakReference As Boolean, once As Boolean)
            If weakReference Then
                _weakHandler = New WeakReference(Of [Delegate])(handler)
            Else
                _handler = handler
            End If
            Me.Once = once
        End Sub

        Public Function TryGetHandler(ByRef handler As [Delegate]) As Boolean
            If _weakHandler Is Nothing Then
                handler = _handler
            ElseIf Not _weakHandler.TryGetTarget(handler) Then
                handler = Nothing
            End If

            If handler Is Nothing Then Return False
            If Once AndAlso Interlocked.CompareExchange(_invoked, 1, 0) <> 0 Then Return False
            Return True
        End Function
    End Class

    Private NotInheritable Class HandlerList
        Private ReadOnly _entries As New List(Of HandlerEntry)
        Private ReadOnly _lock As New ReaderWriterLockSlim

        Public Function Add(handler As [Delegate], weakReference As Boolean, once As Boolean) As IDisposable
            Dim entry As New HandlerEntry(handler, weakReference, once)
            _lock.EnterWriteLock()
            Try
                _entries.Add(entry)
            Finally
                _lock.ExitWriteLock()
            End Try
            Return New SubscriptionToken(Me, entry)
        End Function

        Public Sub Remove(entry As HandlerEntry)
            _lock.EnterWriteLock()
            Try
                _entries.Remove(entry)
            Finally
                _lock.ExitWriteLock()
            End Try
        End Sub

        Public Function GetSnapshot() As HandlerEntry()
            _lock.EnterReadLock()
            Try
                Return _entries.ToArray()
            Finally
                _lock.ExitReadLock()
            End Try
        End Function

        Public Sub Clear()
            _lock.EnterWriteLock()
            Try
                _entries.Clear()
            Finally
                _lock.ExitWriteLock()
            End Try
        End Sub
    End Class

    Private NotInheritable Class SubscriptionToken
        Implements IDisposable

        Private ReadOnly _owner As HandlerList
        Private ReadOnly _entry As HandlerEntry
        Private _disposed As Integer

        Public Sub New(owner As HandlerList, entry As HandlerEntry)
            _owner = owner
            _entry = entry
        End Sub

        Public Sub Dispose() Implements IDisposable.Dispose
            If Interlocked.Exchange(_disposed, 1) = 0 Then _owner.Remove(_entry)
        End Sub
    End Class
End Class
