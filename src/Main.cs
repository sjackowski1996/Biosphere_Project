using Biosphere.Sim;
using Biosphere.UI;
using Biosphere.View;
using Godot;

namespace Biosphere;

/// <summary>
/// Root node. Switches between the New Biosphere screen and a running game.
/// </summary>
public partial class Main : Node
{
    private Node _current;
    private MapSettings _lastSettings;

    public override void _Ready()
    {
        GetWindow().Title = "The Biosphere Project (prototype)";
        ShowNewGame();
        DevFlags.Apply(this);
    }

    /// <summary>Used by <see cref="DevFlags"/> to skip the menu.</summary>
    public GameScreen StartGameNow(MapSettings settings)
    {
        StartGame(settings);
        return (GameScreen)_current;
    }

    private void Swap(Node next)
    {
        _current?.QueueFree();
        _current = next;
        AddChild(next);
    }

    private void ShowNewGame()
    {
        var screen = new NewGameScreen { Name = "NewGame" };
        screen.Init(_lastSettings);
        screen.StartRequested += StartGame;
        Swap(screen);
    }

    private void StartGame(MapSettings settings)
    {
        _lastSettings = settings.Clone();
        var game = new GameScreen { Name = "Game" };
        game.Init(settings);
        game.ExitToMenu += () => CallDeferred(MethodName.ShowNewGameDeferred);
        game.Restart += s => { _lastSettings = s.Clone(); CallDeferred(MethodName.RestartDeferred); };
        Swap(game);
    }

    private void ShowNewGameDeferred() => ShowNewGame();
    private void RestartDeferred() => StartGame(_lastSettings);
}
