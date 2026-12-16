using Godot;

namespace Biosphere.View;

/// <summary>
/// Fixed top-down camera: WASD or arrows to pan, middle mouse drag, wheel zooms
/// toward the cursor. No rotation, per the design doc.
/// </summary>
public partial class GameCamera : Camera2D
{
    public float MinZoom = 0.2f, MaxZoom = 4f;
    public float PanSpeed = 900f;
    public Rect2 Bounds;

    private bool _dragging;

    public override void _Ready()
    {
        Zoom = new Vector2(1.25f, 1.25f);
    }

    public override void _Process(double delta)
    {
        var dir = Vector2.Zero;
        if (Input.IsKeyPressed(Key.W) || Input.IsKeyPressed(Key.Up)) dir.Y -= 1;
        if (Input.IsKeyPressed(Key.S) || Input.IsKeyPressed(Key.Down)) dir.Y += 1;
        if (Input.IsKeyPressed(Key.A) || Input.IsKeyPressed(Key.Left)) dir.X -= 1;
        if (Input.IsKeyPressed(Key.D) || Input.IsKeyPressed(Key.Right)) dir.X += 1;
        if (GameSettings.Current.EdgePan && dir == Vector2.Zero && GetWindow().HasFocus())
        {
            // Edge scrolling: the mouse against a screen edge pans that way.
            var vp = GetViewport().GetVisibleRect().Size;
            var m = GetViewport().GetMousePosition();
            const float edge = 4f;
            if (m.X >= 0 && m.Y >= 0 && m.X <= vp.X && m.Y <= vp.Y)
            {
                if (m.X <= edge) dir.X -= 1;
                else if (m.X >= vp.X - edge) dir.X += 1;
                if (m.Y <= edge) dir.Y -= 1;
                else if (m.Y >= vp.Y - edge) dir.Y += 1;
            }
        }
        if (dir != Vector2.Zero && GetViewport().GuiGetFocusOwner() is not LineEdit)
        {
            float speed = PanSpeed * (Input.IsKeyPressed(Key.Shift) ? 2.5f : 1f);
            Position += dir.Normalized() * speed * (float)delta / Zoom.X;
            ClampToBounds();
        }
    }

    /// <summary>Handles camera input. Returns true if the event was used.</summary>
    public bool HandleInput(InputEvent e)
    {
        if (e is InputEventMouseButton mb)
        {
            if (mb.ButtonIndex == MouseButton.Middle)
            {
                _dragging = mb.Pressed;
                return true;
            }
            if (mb.Pressed && (mb.ButtonIndex == MouseButton.WheelUp || mb.ButtonIndex == MouseButton.WheelDown))
            {
                float factor = mb.ButtonIndex == MouseButton.WheelUp ? 1.15f : 1f / 1.15f;
                ZoomAt(GetGlobalMousePosition(), factor);
                return true;
            }
        }
        else if (e is InputEventMouseMotion mm && _dragging)
        {
            Position -= mm.Relative / Zoom.X;
            ClampToBounds();
            return true;
        }
        return false;
    }

    public void ZoomAt(Vector2 worldPoint, float factor)
    {
        float old = Zoom.X;
        float z = Mathf.Clamp(old * factor, MinZoom, MaxZoom);
        Zoom = new Vector2(z, z);
        // Keep the point under the cursor fixed.
        Position = worldPoint + (Position - worldPoint) * (old / z);
        ClampToBounds();
    }

    public void CenterOn(Vector2 worldPoint)
    {
        Position = worldPoint;
        ClampToBounds();
    }

    private void ClampToBounds()
    {
        if (Bounds.Size == Vector2.Zero) return;
        Position = new Vector2(
            Mathf.Clamp(Position.X, Bounds.Position.X, Bounds.End.X),
            Mathf.Clamp(Position.Y, Bounds.Position.Y, Bounds.End.Y));
    }
}
