Imports System.Threading

''' <summary>
''' Executes parallel computations in a background thread and safely exchanges data with the
''' main thread using double buffering.
''' </summary>
Public NotInheritable Class BackgroundComputeAgent(Of T As Structure)
    Implements IDisposable

    Private ReadOnly _targetIntervalMs As Integer
    Private ReadOnly _dataLength As Integer
    Private ReadOnly _computeFunc As Func(Of Integer, T)   ' Delegate for computing a single element
    Private ReadOnly _onDataReady As Action(Of T())        ' Callback when data is ready (executed on main thread)
    Private ReadOnly _token As CancellationToken

    Private _bufferCurrent As T()      ' Current buffer for rendering (read by main thread)
    Private _bufferBackground As T()   ' Background buffer for computation (written by child thread)

    ' 0 = producer may write, 1 = completed buffer is ready, 2 = consumer is swapping
    Private _bufferState As Integer
    Private ReadOnly _cts As New CancellationTokenSource
    Private _workerTask As Task
    Private disposedValue As Boolean

    ''' <summary>
    ''' Initializes a new instance of the <see cref="BackgroundComputeAgent(Of T)"/> class.
    ''' </summary>
    ''' <param name="dataLength">Length of the data array</param>
    ''' <param name="computeFunc">Delegate for computing a single element (index => new value)</param>
    ''' <param name="onDataReady">Callback when data is ready (executed on main thread)</param>
    ''' <param name="targetIntervalMs">Target computation interval (in milliseconds), default 33ms (≈ 30fps).</param>
    Public Sub New(dataLength As Integer, computeFunc As Func(Of Integer, T),
                   onDataReady As Action(Of T()), Optional targetIntervalMs As Integer = 33)
        If dataLength <= 0 Then
            Throw New ArgumentException("dataLength must be greater than 0", NameOf(dataLength))
        End If
        If targetIntervalMs < 0 Then
            Throw New ArgumentOutOfRangeException(NameOf(targetIntervalMs), "The interval cannot be negative.")
        End If
        ArgumentNullException.ThrowIfNull(computeFunc)
        ArgumentNullException.ThrowIfNull(onDataReady)

        _dataLength = dataLength
        _computeFunc = computeFunc
        _onDataReady = onDataReady
        _targetIntervalMs = targetIntervalMs
        _token = _cts.Token

        ' Initialize double buffers
        _bufferCurrent = New T(_dataLength - 1) {}
        _bufferBackground = New T(_dataLength - 1) {}
    End Sub

    ''' <summary>
    ''' Starts background computation. No effect if already running.
    ''' </summary>
    ''' <remarks>
    ''' Call this method during the "Initialize" phase of your game app.
    ''' </remarks>
    Public Sub BeginCompute()
        ObjectDisposedException.ThrowIf(disposedValue, NameOf(BackgroundComputeAgent(Of T)))
        If _token.IsCancellationRequested Then
            Throw New InvalidOperationException("The computation agent cannot be restarted after it has been stopped.")
        End If
        If _workerTask IsNot Nothing AndAlso Not _workerTask.IsCompleted Then Exit Sub
        _workerTask = Task.Run(AddressOf WorkerLoop)
    End Sub

    ''' <summary>
    ''' Stops background computation.
    ''' </summary>
    ''' <remarks>
    ''' Call this method during the "UnloadContent" or "Dispose" phases of your game app.
    ''' An agent cannot be restarted after it has been stopped.
    ''' </remarks>
    Public Sub EndCompute()
        If disposedValue Then Exit Sub
        If Not _cts.IsCancellationRequested Then _cts.Cancel()
    End Sub

    ''' <summary>
    ''' Waits for the background task to fully stop. Returns False if timeout.
    ''' </summary>
    ''' <param name="timeoutMs">Timeout in milliseconds</param>
    ''' <returns>True if the task stopped within the timeout, False otherwise</returns>
    Public Function WaitForStop(Optional timeoutMs As Integer = 3000) As Boolean
        If timeoutMs < Timeout.Infinite Then
            Throw New ArgumentOutOfRangeException(NameOf(timeoutMs), "The timeout must be -1 or non-negative.")
        End If
        If _workerTask Is Nothing Then Return True
        Return _workerTask.Wait(timeoutMs)
    End Function

    ''' <summary>
    ''' Current buffer data, read by main thread.
    ''' </summary>
    ''' <returns>Array of computed values</returns>
    Public ReadOnly Property CurrentBufferData As T()
        Get
            Return _bufferCurrent
        End Get
    End Property

    ''' <summary>
    ''' Main thread call: Checks and triggers data exchange between buffers.
    ''' </summary>
    ''' <remarks>
    ''' Call this method during the main thread's "Update" phase.
    ''' </remarks>
    ''' <returns>Whether a data exchange occurred</returns>
    <Obsolete("For clarity, use the TrySwapBuffer method instead.")>
    Public Function TrySwap() As Boolean
        Return TrySwapBuffer()
    End Function

    ''' <summary>
    ''' Main thread call: Checks and triggers data exchange between buffers.
    ''' </summary>
    ''' <remarks>
    ''' Call this method during the main thread's "Update" phase.
    ''' </remarks>
    ''' <returns>Whether a data exchange occurred</returns>
    Public Function TrySwapBuffer() As Boolean
        If Interlocked.CompareExchange(_bufferState, 2, 1) = 1 Then
            Dim temp = _bufferCurrent
            _bufferCurrent = _bufferBackground
            _bufferBackground = temp

            Try
                _onDataReady.Invoke(_bufferCurrent)
                Return True
            Finally
                Interlocked.Exchange(_bufferState, 0)
            End Try
        End If
        Return False
    End Function

    ''' <summary>
    ''' Background worker loop that runs in child thread.
    ''' </summary>
    ''' <remarks>
    ''' This method is called by the background task to perform the actual computation.
    ''' </remarks>
    ''' <returns>Task that represents the asynchronous operation</returns>
    ''' <exception cref="OperationCanceledException">If the task is canceled</exception>
    Private Async Function WorkerLoop() As Task
        Do Until _token.IsCancellationRequested
            While Interlocked.CompareExchange(_bufferState, 0, 0) <> 0
                Try
                    Await Task.Delay(1, _token)
                Catch ex As OperationCanceledException When _token.IsCancellationRequested
                    Exit Function
                End Try
            End While

            Dim startTime = Stopwatch.GetTimestamp()
            Try
                Dim options As New ParallelOptions With {.CancellationToken = _token}
                Parallel.For(0, _dataLength, options, Sub(i) _bufferBackground(i) = _computeFunc(i))
            Catch ex As OperationCanceledException When _token.IsCancellationRequested
                Return
            End Try
            Interlocked.Exchange(_bufferState, 1)

            Dim elapsedMs = (Stopwatch.GetTimestamp() - startTime) * 1000.0 / Stopwatch.Frequency
            If elapsedMs < _targetIntervalMs Then
                Dim delayMs = CInt(_targetIntervalMs - elapsedMs)
                Try
                    Await Task.Delay(delayMs, _token)
                Catch ex As OperationCanceledException When _token.IsCancellationRequested
                    Exit Function
                End Try
            End If
        Loop
    End Function

    ''' <summary>
    ''' Disposes of the background compute agent.
    ''' </summary>
    Public Sub Dispose() Implements IDisposable.Dispose
        Dispose(True)
        GC.SuppressFinalize(Me)
    End Sub

    Private Sub Dispose(disposing As Boolean)
        If Not disposedValue Then
            If disposing Then
                EndCompute()
                Try
                    WaitForStop(3000)
                Finally
                    If _workerTask Is Nothing OrElse _workerTask.IsCompleted Then _cts.Dispose()
                End Try
            End If
            disposedValue = True
        End If
    End Sub
End Class