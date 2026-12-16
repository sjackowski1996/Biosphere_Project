using Biosphere.Sim;
using Biosphere.UI;
using Biosphere.View;
using Godot;

namespace Biosphere;

/// <summary>
/// Root node. Switches between the title screen, the New Biosphere screen and a running game.
/// </summary>
public partial class Main : Node
{
    private Node _current;
    private MapSettings _lastSettings;

    public override void _Ready()
    {
        GetWindow().Title = "The Biosphere Project (prototype)";
        GameSettings.Current.Apply(GetWindow());
        ShowTitle();
        DevFlags.Apply(this);
    }

    /// <summary>Used by <see cref="DevFlags"/> to skip the menu.</summary>
    public GameScreen StartGameNow(MapSettings settings)
    {
        StartGame(settings);
        return (GameScreen)_current;
    }

    /// <summary>Used by <see cref="DevFlags"/> to open a save straight away.</summary>
    public GameScreen LoadGameNow(Simulation sim, SaveInfo info)
    {
        StartLoaded(sim, info);
        return (GameScreen)_current;
    }

    public Node CurrentScreen => _current;

    private void Swap(Node next)
    {
        _current?.QueueFree();
        _current = next;
        AddChild(next);
    }

    public void ShowTitle()
    {
        var title = new TitleScreen { Name = "Title" };
        title.NewGameRequested += () => CallDeferred(MethodName.ShowNewGame);
        title.LoadRequested += (sim, info) => StartLoadedDeferred(sim, info);
        Swap(title);
    }

    public void ShowNewGame()
    {
        var screen = new NewGameScreen { Name = "NewGame" };
        screen.Init(_lastSettings);
        screen.StartRequested += StartGame;
        screen.BackRequested += () => CallDeferred(MethodName.ShowTitle);
        Swap(screen);
    }

    private void StartGame(MapSettings settings)
    {
        _lastSettings = settings.Clone();
        var game = new GameScreen { Name = "Game" };
        game.Init(settings);
        Hook(game);
    }

    private void StartLoaded(Simulation sim, SaveInfo info)
    {
        _lastSettings = sim.Settings.Clone();
        var game = new GameScreen { Name = "Game" };
        game.Init(sim, info);
        Hook(game);
    }

    private Simulation _pendingSim;
    private SaveInfo _pendingInfo;

    /// <summary>Loads happen from button handlers inside the old screen, so the swap waits a frame.</summary>
    private void StartLoadedDeferred(Simulation sim, SaveInfo info)
    {
        _pendingSim = sim;
        _pendingInfo = info;
        CallDeferred(MethodName.FinishPendingLoad);
    }

    private void FinishPendingLoad()
    {
        if (_pendingSim == null) return;
        var (sim, info) = (_pendingSim, _pendingInfo);
        _pendingSim = null;
        _pendingInfo = null;
        StartLoaded(sim, info);
    }

    /// <summary>Wires a game's menu events and shows it. Init must already have run.</summary>
    private void Hook(GameScreen game)
    {
        game.ExitToMenu += () => CallDeferred(MethodName.ShowTitle);
        game.Restart += s => { _lastSettings = s.Clone(); CallDeferred(MethodName.RestartDeferred); };
        game.LoadRequested += StartLoadedDeferred;
        Swap(game);
    }

    private void RestartDeferred() => StartGame(_lastSettings);
}
