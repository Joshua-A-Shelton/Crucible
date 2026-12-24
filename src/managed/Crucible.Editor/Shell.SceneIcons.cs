using System.Numerics;
using Crucible.Ecs;
using Crucible.Scenes;
using Crucible.UI;

namespace Crucible.Editor;

/// <summary>
/// What extensions add to the views for a component (ADR 0185): its icon
/// where each entity with it is, clicked to select it, and controls in the
/// corner while the selected one has it.
/// </summary>
internal sealed partial class Shell
{
    internal const float SceneIconRadius = 11;

    private readonly List<(Func<ComponentId?> Component, string Icon, EditorContext Owner)> _sceneIcons = [];
    private readonly List<ViewportControls> _viewportControls = [];

    private sealed record ViewportControls(Func<Entity, bool> Has, Func<UIElement> Create, EditorContext Owner);

    internal void AddSceneIcon<T>(EditorContext owner) where T : unmanaged
    {
        string icon = EditorIcons.OfComponent(typeof(T));
        if (icon.Length == 0 || !EditorIcons.Has(icon))
        {
            LogWarning($"{owner.Extension}: {typeof(T).Name} has no icon to show in the scene; give it a [ComponentIcon]");
            return;
        }
        (Func<ComponentId?>, string, EditorContext) added = (Registered<T>, icon, owner);
        _sceneIcons.Add(added);
        owner.OnStop(() => _sceneIcons.Remove(added));
    }

    // Asked each time: extensions start before a game's components are known.
    private static ComponentId? Registered<T>() where T : unmanaged
    {
        try
        {
            return Components.Of<T>();
        }
        catch (InvalidOperationException)
        {
            return null; // nothing has it
        }
    }

    internal void AddViewportControls(Func<Entity, bool> has, Func<UIElement> create, EditorContext owner)
    {
        ViewportControls controls = new(has, create, owner);
        _viewportControls.Add(controls);
        owner.OnStop(() =>
        {
            _viewportControls.Remove(controls);
            foreach (SceneView view in SceneViews())
            {
                view.Corner.Remove(controls);
            }
        });
    }

    // Where each entity's icon is in a view, farthest first; none in one
    // with no tool, where a click selects nothing.
    private List<(Entity Entity, string Icon, Vector2 At, float Depth)> SceneIconsIn(SceneView view)
    {
        List<(Entity Entity, string Icon, Vector2 At, float Depth)> found = [];
        if (_sceneIcons.Count == 0 || !_context.HasWorld || view.Tool is null || !ShowsDocument(view))
        {
            return found;
        }
        World world = World;
        foreach ((Func<ComponentId?> registered, string icon, _) in _sceneIcons)
        {
            if (registered() is not { } component)
            {
                continue;
            }
            using Query query = world.CreateQuery([component]);
            IconCollector collector = new() { Found = [] };
            query.ForEachChunk(ref collector);
            foreach (Entity entity in collector.Found)
            {
                Vector3 place = world.ComputeWorldTransform(entity).Translation;
                if (view.Camera.Project(place, view.ActualSize) is { } at &&
                    at.X > -SceneIconRadius && at.Y > -SceneIconRadius &&
                    at.X < view.ActualSize.X + SceneIconRadius && at.Y < view.ActualSize.Y + SceneIconRadius)
                {
                    found.Add((entity, icon, at, Vector3.Dot(place - view.Camera.Position, view.Camera.Forward)));
                }
            }
        }
        found.Sort((a, b) => b.Depth.CompareTo(a.Depth));
        return found;
    }

    private struct IconCollector : IChunkJob
    {
        public List<Entity> Found;

        public readonly void Execute(in ChunkView chunk) => Found.AddRange(chunk.Entities);
    }

    internal void DrawSceneIcons(SceneView view, ToolView tool, ToolCanvas canvas)
    {
        Vector4 plain = Theme.Color("text"), chosen = Theme.Color("accent");
        foreach ((Entity entity, string icon, Vector2 at, _) in SceneIconsIn(view))
        {
            canvas.Icon(icon, at, Selection.All.Contains(entity) ? chosen : plain);
        }
    }

    /// <summary>The nearest entity whose icon is at a point of a view; none if there's no icon there.</summary>
    internal Entity SceneIconAt(SceneView view, Vector2 at) =>
        SceneIconsIn(view).LastOrDefault(icon => Vector2.Distance(icon.At, at) <= SceneIconRadius).Entity;

    // Each frame: each view's corner has the controls of what's selected.
    private void ShowViewportControls(SceneView view)
    {
        if (_viewportControls.Count == 0)
        {
            return;
        }
        Entity selected = Selection.Selected;
        bool shows = ShowsDocument(view) && HasLive(selected);
        foreach (ViewportControls controls in _viewportControls.ToArray())
        {
            bool wanted = shows && controls.Has(selected), shown = view.Corner.Shown.ContainsKey(controls);
            if (wanted && !shown)
            {
                Guard(controls.Owner, "Scene.AddViewportControls", () => view.Corner.Show(controls, controls.Create()));
            }
            else if (!wanted && shown)
            {
                view.Corner.Remove(controls);
            }
        }
    }
}
