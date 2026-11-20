''' <summary>
''' A specific interface to define a game state. Designed for the state machine pattern
''' with <see cref="GameStateMachine"/>.
''' </summary>
Public Interface IGameState
    ''' <summary>
    ''' Method to enter the state.
    ''' </summary>
    Sub EnterState()
    ''' <summary>
    ''' Property to get the next state.
    ''' </summary>
    ''' <returns>The next state.</returns>
    ReadOnly Property NextState As IGameState
End Interface

''' <summary>
''' A general-purpose game state machine to manage <see cref="IGameState"/> instances.
''' Useful when implementing a state machine pattern in your game project.
''' </summary>
''' <remarks>
''' This class is not inheritable, designed for use as a standalone state machine.
''' </remarks>
Public NotInheritable Class GameStateMachine
    Private _gameState As IGameState

    ''' <summary>
    ''' Property to get the current state.
    ''' </summary>
    ''' <returns>The current state.</returns>
    Public ReadOnly Property CurrentState As IGameState
        Get
            Return _gameState
        End Get
    End Property

    ''' <summary>
    ''' Constructor to initialize the game machine with an initial state.
    ''' </summary>
    ''' <param name="initialState">The initial state.</param>
    Public Sub New(initialState As IGameState)
        ArgumentNullException.ThrowIfNull(initialState)
        _gameState = initialState
    End Sub

    ''' <summary>
    ''' Method to trigger a state change.
    ''' </summary>
    Public Sub TriggerStateChange()
        Dim currentState = _gameState
        currentState.EnterState()

        Dim nextState = currentState.NextState
        If nextState Is Nothing Then
            Throw New InvalidOperationException("The current state did not provide a next state.")
        End If

        _gameState = nextState
    End Sub
End Class