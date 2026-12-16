using System.Runtime.Loader;
using System.Text;
using System.Text.Json;
using Crucible.Assets;

namespace Crucible.UI;

/// <summary>
/// A screen's arrangement from a <c>.crui</c> asset (ADR 0167): a tree of
/// elements, each with its type, name, classes, and properties. The file
/// holds the arrangement; behaviour stays in code, which finds named
/// elements to bind and handle:
/// <code>
/// UILayout hud = UILayout.Load(MyUi.Hud);
/// hud.Find&lt;Label&gt;("Health").Bind(() =&gt; player.Health, v =&gt; $"HP {v}");
/// GameUI.Root.Content = hud.Root;
/// </code>
/// In the editor's Play a layout is built again when its file changes,
/// keeping its named elements (and so their bindings and handlers).
/// </summary>
public sealed class UILayout
{
    private static readonly Dictionary<string, (Type Type, Func<UIElement> Create)> _types = new(StringComparer.Ordinal);
    private static readonly List<WeakReference<UILayout>> _loaded = [];
    private static bool _engineTypes;
    private static readonly Lock _engineTypesLock = new();

    private readonly Dictionary<string, UIElement> _named = new(StringComparer.Ordinal);

    // The file it was last built from: what a kept element had, so what a changed file drops goes back.
    private UILayoutNode _node;

    private UILayout(AssetId id, UIElement root, UILayoutNode node)
    {
        Id = id;
        Root = root;
        _node = node;
    }

    /// <summary>The asset it was loaded from; none for one parsed from text.</summary>
    public AssetId Id { get; }

    /// <summary>Its top element: set it as a root's content, or add it to a panel.</summary>
    public UIElement Root { get; private set; }

    /// <summary>
    /// Builds the layout asset <paramref name="id"/>. Throws if it isn't
    /// there, or names a type or property that doesn't exist.
    /// </summary>
    public static UILayout Load(AssetId id)
    {
        byte[] bytes = AssetSource.Read(id) ?? throw new InvalidOperationException($"the UI layout {id} isn't there");
        UILayout layout = Build(id, UILayoutNode.Parse(Imported(bytes)), null);
        lock (_loaded)
        {
            _loaded.RemoveAll(weak => !weak.TryGetTarget(out _));
            _loaded.Add(new WeakReference<UILayout>(layout));
        }
        return layout;
    }

    /// <summary>Builds a layout from a <c>.crui</c> file's text (tests, tools).</summary>
    public static UILayout Parse(string json) => Build(AssetId.None, UILayoutNode.Parse(Encoding.UTF8.GetBytes(json)), null);

    /// <summary>The element named <paramref name="name"/>; throws if there's none, or it isn't a <typeparamref name="T"/>.</summary>
    public T Find<T>(string name) where T : UIElement =>
        _named.TryGetValue(name, out UIElement? element)
            ? element as T ?? throw new InvalidOperationException(
                $"the layout's {name} is a {element.GetType().Name}, not a {typeof(T).Name}")
            : throw new InvalidOperationException($"the layout has no element named {name}");

    /// <summary>
    /// Makes element type <typeparamref name="T"/> available to layouts as
    /// <paramref name="name"/>. The engine's controls and a game's own are
    /// registered by generated code; call it for a type made otherwise.
    /// </summary>
    public static void RegisterType<T>(string name) where T : UIElement, new()
    {
        lock (_types)
        {
            _types[name] = (typeof(T), static () => new T());
        }
    }

    /// <summary>The types layouts can name, by name (the layout editor's list).</summary>
    internal static IReadOnlyList<(string Name, Type Type)> Types
    {
        get
        {
            EnsureEngineTypes();
            lock (_types)
            {
                return [.. _types.Select(entry => (entry.Key, entry.Value.Type)).OrderBy(entry => entry.Key, StringComparer.Ordinal)];
            }
        }
    }

    internal static Type? TypeNamed(string name)
    {
        EnsureEngineTypes();
        lock (_types)
        {
            return _types.TryGetValue(name, out (Type Type, Func<UIElement> Create) entry) ? entry.Type : null;
        }
    }

    /// <summary>A game's code unloaded (hot reload, Stop): its types go, so its context can be collected.</summary>
    internal static void Forget(AssemblyLoadContext context)
    {
        lock (_types)
        {
            foreach (string name in _types.Where(entry => AssemblyLoadContext.GetLoadContext(entry.Value.Type.Assembly) == context)
                         .Select(entry => entry.Key).ToArray())
            {
                _types.Remove(name);
            }
        }
    }

    /// <summary>An asset was imported again (the editor): layouts loaded from it are built again.</summary>
    internal static void AssetChanged(AssetId id)
    {
        UILayout[] live;
        lock (_loaded)
        {
            live = [.. _loaded.Select(weak => weak.TryGetTarget(out UILayout? layout) ? layout : null)
                .Where(layout => layout is not null && layout.Id == id)!];
        }
        if (live.Length == 0 || AssetSource.Read(id) is not { } bytes)
        {
            return;
        }
        UILayoutNode node;
        try
        {
            node = UILayoutNode.Parse(Imported(bytes));
        }
        catch (InvalidDataException exception)
        {
            Diagnostics.Log.Error($"Crucible.UI: the UI layout {id} can't be read ({exception.Message}): kept as it was");
            return;
        }
        foreach (UILayout layout in live)
        {
            try
            {
                layout.Rebuild(node);
            }
            catch (InvalidDataException exception)
            {
                Diagnostics.Log.Error($"Crucible.UI: the UI layout {id} can't be built ({exception.Message})");
            }
        }
    }

    /// <summary>Built again from a file's text, as a changed asset is (tests).</summary>
    internal void Reload(string json) => Rebuild(UILayoutNode.Parse(Encoding.UTF8.GetBytes(json)));

    // Built again from a changed file: named elements of the same type, and
    // the top element, are kept (emptied, then filled from the file), so code
    // holding them, their bindings, and their handlers carry on. What the
    // old file set and the new one doesn't goes back to its default (ADR
    // 0168); what code set and no file did stays.
    private void Rebuild(UILayoutNode node)
    {
        Dictionary<string, UIElement> keep = new(_named, StringComparer.Ordinal);
        Dictionary<string, UILayoutNode> was = new(StringComparer.Ordinal);
        foreach ((UILayoutNode each, _) in _node.Walk())
        {
            if (each.Name.Length > 0)
            {
                was.TryAdd(each.Name, each);
            }
        }
        UILayout built = Build(Id, node, new Reuse(keep, Root, was, _node));
        _node = node;
        _named.Clear();
        foreach ((string name, UIElement element) in built._named)
        {
            _named[name] = element;
        }
        Root = built.Root;
    }

    // What a rebuild keeps: the elements, and the file nodes they were built from.
    private sealed record Reuse(Dictionary<string, UIElement> Named, UIElement Root,
        Dictionary<string, UILayoutNode> Nodes, UILayoutNode RootNode);

    private static UILayout Build(AssetId id, UILayoutNode node, Reuse? reuse)
    {
        EnsureEngineTypes();
        Dictionary<string, UIElement> named = new(StringComparer.Ordinal);
        UIElement root = Create(node, named, reuse, isRoot: true, "", null);
        UILayout layout = new(id, root, node);
        foreach ((string name, UIElement element) in named)
        {
            layout._named[name] = element;
        }
        return layout;
    }

    /// <summary>A file's elements, built, with which node made which (the layout editor's preview).</summary>
    internal static UIElement Build(UILayoutNode node, Dictionary<UILayoutNode, UIElement> made)
    {
        EnsureEngineTypes();
        return Create(node, new Dictionary<string, UIElement>(StringComparer.Ordinal), null, isRoot: true, "", made);
    }

    private static UIElement Create(UILayoutNode node, Dictionary<string, UIElement> named,
        Reuse? reuse, bool isRoot, string path,
        Dictionary<UILayoutNode, UIElement>? made)
    {
        string where = node.Name.Length > 0 ? node.Name : path.Length > 0 ? path : "the top element";
        Type? type = TypeNamed(node.Type) ??
                     throw new InvalidDataException($"{where}: there's no element type {node.Type}");
        UIElement? element = null;
        if (reuse is { } old)
        {
            UIElement? candidate = isRoot ? old.Root : node.Name.Length > 0 ? old.Named.GetValueOrDefault(node.Name) : null;
            if (candidate is not null && candidate.GetType() == type)
            {
                element = candidate;
                Detach(element);
                UILayoutNode? before = isRoot ? old.RootNode : old.Nodes.GetValueOrDefault(node.Name);
                if (before is not null)
                {
                    ResetDropped(element, before, node);
                }
            }
        }
        if (element is null)
        {
            lock (_types)
            {
                element = _types[node.Type].Create();
            }
        }
        made?.Add(node, element);
        if (node.Name.Length > 0)
        {
            if (!named.TryAdd(node.Name, element))
            {
                throw new InvalidDataException($"two elements are named {node.Name}");
            }
            element.Name = node.Name;
        }
        foreach (string name in node.Classes)
        {
            element.Classes.Add(name);
        }
        foreach ((string name, JsonElement value) in node.Properties.OrderBy(property => LayoutProperties.Order(property.Key)))
        {
            try
            {
                Apply(element, name, value);
            }
            catch (InvalidDataException exception)
            {
                throw new InvalidDataException($"{where}'s {name}: {exception.Message}");
            }
        }
        for (int i = 0; i < node.Children.Count; ++i)
        {
            UIElement child = Create(node.Children[i], named, reuse, isRoot: false, $"{where} > {node.Children[i].Type} {i + 1}", made);
            AddChild(element, child, where);
        }
        return element;
    }

    // The layout table's properties the old node set and the new one doesn't,
    // back to a new element's values. Styled ones were cleared already.
    private static void ResetDropped(UIElement element, UILayoutNode before, UILayoutNode after)
    {
        UIElement? fresh = null;
        foreach ((string name, _) in before.Properties)
        {
            if (after.Properties.Any(property => property.Key == name) ||
                LayoutProperties.Find(name, element.GetType()) is not { } property)
            {
                continue;
            }
            if (fresh is null)
            {
                lock (_types)
                {
                    fresh = _types[after.Type].Create();
                }
            }
            property.Reset(element, fresh);
        }
    }

    /// <summary>A property by name: the layout table's, else a styled property the element has.</summary>
    internal static void Apply(UIElement element, string name, JsonElement value)
    {
        Type type = element.GetType();
        if (LayoutProperties.Find(name, type) is { } property)
        {
            property.Apply(element, value);
            return;
        }
        if (StyledProperty.Find(name) is { } styled && styled.AppliesTo(type))
        {
            styled.SetFromJson(element, value);
            return;
        }
        throw new InvalidDataException($"a {type.Name} has no property {name}");
    }

    /// <summary>What can hold children: panels any number, a button's or scroll view's content one.</summary>
    internal static int ChildLimit(Type type) =>
        typeof(Panel).IsAssignableFrom(type) ? int.MaxValue
        : typeof(ButtonBase).IsAssignableFrom(type) || typeof(ScrollView).IsAssignableFrom(type) ? 1
        : 0;

    private static void AddChild(UIElement parent, UIElement child, string where)
    {
        switch (parent)
        {
            case Panel panel:
                panel.Add(child);
                break;
            case ButtonBase button when button.Content is null:
                button.Content = child;
                break;
            case ScrollView scroll when scroll.Content is null:
                scroll.Content = child;
                break;
            case ButtonBase or ScrollView:
                throw new InvalidDataException($"{where} holds one element");
            default:
                throw new InvalidDataException($"{where} is a {parent.GetType().Name}, which holds no elements");
        }
    }

    // A kept element leaves its old parent and lets go of its old children,
    // classes, and values set in code; the file's are applied again.
    private static void Detach(UIElement element)
    {
        switch (element.Parent)
        {
            case Panel panel:
                panel.Remove(element);
                break;
            case ButtonBase button when button.Content == element:
                button.Content = null;
                break;
            case ScrollView scroll when scroll.Content == element:
                scroll.Content = null;
                break;
        }
        switch (element)
        {
            case Panel panel:
                panel.Clear();
                break;
            case ButtonBase button:
                button.Content = null;
                break;
            case ScrollView scroll:
                scroll.Content = null;
                break;
        }
        foreach (string name in element.Classes.ToArray())
        {
            element.Classes.Remove(name);
        }
        element.ClearLocalValues();
    }

    // An imported layout: a ULAY file whose JSON section is the file's text.
    private static byte[] Imported(byte[] bytes)
    {
        using Binary.ImportedFile file = Binary.ImportedFile.Parse(bytes, Kind, KindVersion);
        int section = file.Find(JsonSection);
        return section >= 0 ? file.Read(section) : throw new InvalidDataException("the layout file has no JSON section");
    }

    /// <summary>An imported layout's file kind and version, and its JSON section's tag.</summary>
    public static readonly uint Kind = Binary.Tag.Of("ULAY");

    public const uint KindVersion = 1;

    public static readonly uint JsonSection = Binary.Tag.Of("JSON");

    private static void EnsureEngineTypes()
    {
        // Marked done once registered, so another thread never sees the list half made.
        lock (_engineTypesLock)
        {
            if (_engineTypes)
            {
                return;
            }
            // The engine's own controls, from its generated registration, as the
            // game loader reads a game's.
            Hosting.GameLoader.CreateRegistrations(typeof(UILayout).Assembly).UIElements?.Register();
            _engineTypes = true;
        }
    }
}
