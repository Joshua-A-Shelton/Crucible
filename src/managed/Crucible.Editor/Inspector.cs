using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using Crucible.Assets;
using Crucible.Ecs;
using Crucible.Scenes;
using Crucible.Serialization;
using Crucible.UI;

namespace Crucible.Editor;

/// <summary>
/// The selection's components (ADR 0069): a <see cref="ComponentSection"/>
/// for each saved component, its fields' editors made from the type's
/// generated field table. Edits change the component's JSON and write it
/// back, each an undo step (a drag of a number or a color, one step). Values
/// are read again every frame, so a handle drag shows here as it happens.
/// Fields of a prefab instance that differ from the prefab are marked, with
/// Revert and Apply in their right-click menu (ADR 0150).
/// </summary>
public sealed class InspectorPanel : EditorPanel
{
    private readonly Shell _shell;
    private readonly Label _title = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _add = new("Add Component") { HorizontalAlignment = HorizontalAlignment.End };
    // Sections one unit apart over the divider color: hairlines between them (ADR 0129).
    private readonly StackPanel _sections = new() { Spacing = 1, VerticalAlignment = VerticalAlignment.Start };
    // With nothing selected (ADR 0133): an icon, what's going on, and what to do.
    private readonly StackPanel _empty = new() { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly DockPanel _header = new();
    // What a workspace shows here (ADR 0119): its element, and its title's second part.
    private readonly StackPanel _tabContent = new();
    private readonly Icon _arrow = EditorIcons.Icon("chevron-right");
    private readonly Label _detail = new() { VerticalAlignment = VerticalAlignment.Center, Trimming = TextTrimming.End };
    private Entity _entity;
    private Entity[] _entities = [];
    private string? _shape; // the entity and its component names, when the sections were made (null: not yet)
    private bool _stale = true;
    private PrefabValues? _prefab;

    internal InspectorPanel(Shell shell) : base("Inspector", "Inspector")
    {
        _shell = shell;
        _title.Classes.Add("inspector-title");
        _sections.Classes.Add("inspector-sections");
        _empty.Classes.Add("empty-state");
        Icon emptyIcon = EditorIcons.Icon("mouse-pointer-click");
        emptyIcon.Classes.Add("empty-icon");
        Label emptyTitle = new("Nothing selected") { HorizontalAlignment = HorizontalAlignment.Center };
        emptyTitle.Classes.Add("placeholder");
        Label emptyHint = new("Select an entity or an asset to see it here.")
        {
            Wrap = true,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        emptyHint.Classes.Add("empty-hint");
        _empty.Add(emptyIcon);
        _empty.Add(emptyTitle);
        _empty.Add(emptyHint);
        _add.Clicked += _ => ShowAddMenu();
        DockPanel header = _header;
        header.Classes.Add("inspector-header");
        DockPanel.SetDock(_add, Dock.Right);
        _tabContent.Classes.Add("component");
        _arrow.Classes.Add("inspector-title-separator");
        _detail.Classes.Add("inspector-title-detail");
        DockPanel title = new();
        DockPanel.SetDock(_title, Dock.Left);
        DockPanel.SetDock(_arrow, Dock.Left);
        title.Add(_title);
        title.Add(_arrow);
        title.Add(_detail);
        header.Add(_add);
        header.Add(title);
        DockPanel page = new();
        DockPanel.SetDock(header, Dock.Top);
        page.Add(header);
        page.Add(new ScrollView { Content = _sections });
        AddChild(page);
    }

    internal Shell Shell => _shell;

    /// <summary>The narrowest and widest the name column can be dragged (ADR 0130).</summary>
    internal const float MinNameWidth = 48, MaxNameWidth = 320;

    private readonly HashSet<FieldEditor> _named = [];

    /// <summary>
    /// The width of the fields' name column (ADR 0130), dragged at any
    /// row's name edge: one for the whole Inspector, kept in the person's
    /// editor settings.
    /// </summary>
    public float NameWidth
    {
        get => _shell.Settings.InspectorNameWidth;
        set
        {
            float width = Math.Clamp(MathF.Round(value), MinNameWidth, MaxNameWidth);
            if (width == _shell.Settings.InspectorNameWidth)
            {
                return;
            }
            _shell.Settings.InspectorNameWidth = width;
            foreach (FieldEditor row in _named)
            {
                row.NameWidth = width;
            }
        }
    }

    // A field row shown in it follows its name width while it's there.
    internal void Track(FieldEditor field, bool shown)
    {
        if (shown)
        {
            _named.Add(field);
            field.NameWidth = NameWidth;
        }
        else
        {
            _named.Remove(field);
        }
    }

    /// <summary>The selected entity being shown (the active one, with several), or <see cref="Entity.Null"/>.</summary>
    public Entity Entity => _entity;

    /// <summary>
    /// Every selected entity shown (ADR 0149): their shared components, a
    /// field whose values differ marked "—", an edit made to them all.
    /// </summary>
    internal IReadOnlyList<Entity> Entities => _entities;

    public IReadOnlyList<ComponentSection> Sections => [.. _sections.Children.OfType<ComponentSection>()];

    /// <summary>The components nothing registers shown (ADR 0154).</summary>
    internal IReadOnlyList<UnregisteredSection> Unregistered => [.. _sections.Children.OfType<UnregisteredSection>()];

    internal PrefabValues? Prefab => _prefab;

    protected override void OnAttached(UIRoot root)
    {
        _shell.SceneChanged += Invalidate;
        _shell.AssetsChanged += Invalidate;
        _shell.GameReloading += Forget;
        _stale = true;
    }

    protected override void OnDetached(UIRoot root)
    {
        _shell.SceneChanged -= Invalidate;
        _shell.AssetsChanged -= Invalidate;
        _shell.GameReloading -= Forget;
    }

    private void Invalidate() => _stale = true;

    // A game's components belong to the build that made them: its sections
    // go before the new build loads, so the old one can unload, and come back
    // from the new build next frame. A field being edited commits first,
    // with the types it began with.
    private void Forget()
    {
        if (Root is { FocusedElement: { } focused } root && Contains(focused))
        {
            root.ClearFocus();
        }
        _sections.Clear();
        _tabContent.Clear();
        _shape = null;
        _stale = true;
    }

    private bool Contains(UIElement element)
    {
        for (UIElement? at = element; at is not null; at = at.Parent)
        {
            if (at == this)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>Each frame, before the viewports render: sections made again if the entity or its components changed, values read again.</summary>
    internal void Update()
    {
        if (_shell.InspectedWorkspace is { InspectorContent: { } content } tab)
        {
            ShowTab(tab, content);
            return;
        }
        _arrow.Visibility = _detail.Visibility = Visibility.Collapsed;
        Entity selected = _shell.HasWorld && _shell.Selection.Selected.Value != 0 && _shell.World.IsAlive(_shell.Selection.Selected)
            ? _shell.Selection.Selected
            : Entity.Null;
        Entity[] all = selected.IsNull ? [] : [.. _shell.Selection.All.Where(_shell.World.IsAlive)];
        AssetEntry? asset = selected.IsNull ? _shell.Database?.Find(_shell.InspectedAsset) : null;
        string shape = !selected.IsNull
            ? $"{string.Join(",", all.Select(entity => entity.Value))}:{string.Join(",", Components(all))}:drawers {_shell.DrawersVersion}"
            : asset is not null ? $"asset:{asset.Id}"
            : "";
        if (shape != _shape || (_stale && selected.Value != _entity.Value))
        {
            Rebuild(selected, all, asset, shape);
        }
        else if (_stale)
        {
            _prefab = selected.IsNull || _entities.Length > 1 ? null : PrefabValues.Of(_shell.World, selected, _shell.Prefabs);
            if (asset is not null && ImportSettings is { } settings)
            {
                settings.Reload(_shell.Database!.SettingsOf(asset.Id));
            }
            Material?.Reload();
        }
        _stale = false;
        _add.Visibility = selected.IsNull ? Visibility.Collapsed : Visibility.Visible;
        // No header over the empty state: it would be an empty strip.
        _header.Visibility = selected.IsNull && asset is null ? Visibility.Collapsed : Visibility.Visible;
        _title.Text = _entities.Length > 1 ? $"{_entities.Length} entities" : !selected.IsNull ? _shell.LabelOf(selected) : asset?.Path ?? "";
        foreach (ComponentSection section in _sections.Children.OfType<ComponentSection>())
        {
            section.Update();
        }
        ImportSettings?.Update();
        Material?.Update();
    }

    /// <summary>The inspected material's section (ADR 0170), if one is shown.</summary>
    public MaterialSection? Material => _sections.Children.OfType<MaterialSection>().FirstOrDefault();

    /// <summary>The inspected asset's import settings section, if one is shown.</summary>
    public ImportSettingsSection? ImportSettings => _sections.Children.OfType<ImportSettingsSection>().FirstOrDefault();

    // The saved components they all have, the transform first, then by name;
    // then those nothing registers they all have (ADR 0154), by name.
    private string[] Components(IReadOnlyList<Entity> entities)
    {
        World world = _shell.World;
        IEnumerable<string> unregistered = entities.Count == 0 ? []
            : entities.Select(entity => (IEnumerable<string>?)UnregisteredComponents.Of(world, entity)?.Keys ?? [])
                .Aggregate((all, each) => all.Intersect(each, StringComparer.Ordinal))
                .Where(name => SavedComponents.Find(name) is null)
                .Order(StringComparer.Ordinal);
        return
        [
            .. SavedComponents.All().Where(saved => entities.All(entity => world.Has(entity, saved.Id)))
                .OrderBy(saved => saved.Type != typeof(LocalTransform) && saved.Type != typeof(Transform2D))
                .ThenBy(saved => saved.Name, StringComparer.Ordinal)
                .Select(saved => saved.Name),
            .. unregistered,
        ];
    }

    // A workspace's own details, in place of the selection's.
    private void ShowTab(Workspace tab, UIElement content)
    {
        if (content.Parent != _tabContent || _tabContent.Parent is null)
        {
            Rebuild(Entity.Null, [], null, "tab");
            (content.Parent as Panel)?.Remove(content); // a closed Inspector's
            _sections.Clear();
            _tabContent.Add(content);
            _sections.Add(_tabContent);
        }
        _stale = true; // for the selection's, when they come back
        _add.Visibility = Visibility.Collapsed;
        _header.Visibility = Visibility.Visible;
        _title.Text = tab.InspectorTitle;
        _detail.Text = _detail.ToolTip = tab.InspectorTitleDetail;
        _arrow.Visibility = _detail.Visibility = tab.InspectorTitleDetail.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>The heading as it reads: "Properties > Fire" (the checks).</summary>
    internal string Heading => _detail.Visibility == Visibility.Visible ? $"{_title.Text} > {_detail.Text}" : _title.Text;

    private void Rebuild(Entity entity, Entity[] entities, AssetEntry? asset, string shape)
    {
        _entity = entity;
        _entities = entities;
        _shape = shape;
        _sections.Clear();
        _tabContent.Clear();
        if (entity.IsNull)
        {
            _prefab = null;
            if (asset is null)
            {
                _sections.Add(_empty);
            }
            else if (asset.Path.EndsWith(Crucible.Assets.Importers.MaterialImporter.FileExtension, StringComparison.OrdinalIgnoreCase))
            {
                // A material's own file, edited in place (ADR 0170).
                _sections.Add(new MaterialSection(this, asset));
            }
            else if (_shell.Database!.SettingsOf(asset.Id) is { } settings)
            {
                _sections.Add(new ImportSettingsSection(this, asset.Id, _shell.Database.SettingsFieldsOf(asset.Id), settings,
                    _shell.Database.ImportExtensionsOf(asset.Id)));
            }
            else
            {
                Label none = new("No import settings") { HorizontalAlignment = HorizontalAlignment.Center };
                none.Classes.Add("placeholder");
                _sections.Add(none);
            }
            return;
        }
        // A prefab's values (overrides, Revert) are one instance's: shown with one selected.
        _prefab = entities.Length > 1 ? null : PrefabValues.Of(_shell.World, entity, _shell.Prefabs);
        foreach (string name in Components(entities))
        {
            if (SavedComponents.Find(name) is { } saved)
            {
                _sections.Add(new ComponentSection(this, saved));
            }
            else
            {
                _sections.Add(new UnregisteredSection(this, name));
            }
        }
    }

    // Add Component's dialog (ADR 0127): the saved components it hasn't
    // (with several, any of them hasn't; added to those, ADR 0149).
    internal void ShowAddMenu()
    {
        if (_entity.IsNull || Root is not { } root)
        {
            return;
        }
        World world = _shell.World;
        Entity[] entities = _entities.Length > 0 ? _entities : [_entity];
        Picker = new ComponentPicker(_shell, entities,
            SavedComponents.All().Where(saved => entities.Any(entity => !world.Has(entity, saved.Id))));
        Picker.Show(_shell.Main.Root);
    }

    /// <summary>Add Component (the checks click it).</summary>
    internal Button AddButton => _add;

    /// <summary>The Add Component dialog opened last (the checks answer it).</summary>
    internal ComponentPicker? Picker { get; private set; }

    /// <summary>"FieldOfViewY" as "Field Of View Y"; "_secret" as "Secret".</summary>
    public static string Pretty(string name)
    {
        string trimmed = name.TrimStart('_');
        StringBuilder text = new();
        for (int i = 0; i < trimmed.Length; ++i)
        {
            char c = trimmed[i];
            // A capital after a digit stays with it: "SpotLight2D" is "Spot Light 2D".
            bool boundary = i > 0 && char.IsUpper(c) && !char.IsDigit(trimmed[i - 1]) &&
                            (!char.IsUpper(trimmed[i - 1]) || (i + 1 < trimmed.Length && char.IsLower(trimmed[i + 1])));
            if (boundary || (i > 0 && char.IsDigit(c) && !char.IsDigit(trimmed[i - 1])))
            {
                text.Append(' ');
            }
            text.Append(i == 0 ? char.ToUpperInvariant(c) : c);
        }
        return text.ToString();
    }
}

/// <summary>
/// One component in the inspector (ADR 0069): a header (its type, a fold,
/// and a menu with Remove Component and Revert All) over a
/// <see cref="FieldEditor"/> for each field. It reads the component's JSON
/// each frame and hands each editor its part.
/// </summary>
public sealed class ComponentSection : UIElement, IFieldOwner
{
    private readonly InspectorPanel _inspector;
    private readonly SavedComponent _saved;
    private readonly StackPanel _fields = new() { Spacing = 3 };
    private readonly IconButton _fold = new("chevron-down", "Fold");
    private readonly Label _name;
    private readonly List<FieldEditor> _editors = [];
    private readonly List<InspectorSection> _sections = [];
    // A custom inspector (ADR 0126) drawing its body, if one is registered.
    private readonly DrawerHost? _host;
    private readonly IDrawerInstance? _drawer;
    private readonly DrawerRegistration? _registration;
    // Its editor (ADR 0120): "Open in Map", or "Open…" with several.
    // Its editors (ADR 0120), an icon naming them in its tooltip (ADR 0124).
    private readonly IconButton _open = new("square-arrow-out-up-right", "Open") { Visibility = Visibility.Collapsed };
    private JsonNode? _value;
    private JsonNode?[] _values = []; // every selected entity's, with several (ADR 0149)
    // Required components (ADR 0157): "Required by …" and the card's warnings,
    // over its fields; a held field's note under it.
    private readonly StackPanel _notices = new() { Spacing = 2 };
    private readonly Label _requiredBy = new("") { Visibility = Visibility.Collapsed };
    private readonly Dictionary<string, Label> _heldNotes = new(StringComparer.Ordinal);
    private string _shownNotices = "";
    private IReadOnlyList<string> _requirers = [];

    internal ComponentSection(InspectorPanel inspector, SavedComponent saved)
    {
        _inspector = inspector;
        _saved = saved;
        _name = new Label(saved.Type.Name) { VerticalAlignment = VerticalAlignment.Center };
        _name.Classes.Add("component-title");
        _fold.Clicked += _ =>
        {
            _fields.Visibility = _fields.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            bool shown = _fields.Visibility == Visibility.Visible;
            _fold.Shows = shown ? "chevron-down" : "chevron-right";
            _fold.ToolTip = shown ? "Fold" : "Unfold";
        };
        IconButton menu = new("ellipsis-vertical", "More");
        menu.Clicked += _ => ShowMenu(menu);
        _open.Clicked += _ => Shell.OpenEntity(Entity, Component);
        DockPanel header = new();
        header.Classes.Add("component-header");
        DockPanel.SetDock(_fold, Dock.Left);
        DockPanel.SetDock(menu, Dock.Right);
        DockPanel.SetDock(_open, Dock.Right);
        // Its icon (ADR 0131), between the fold and the name.
        Icon icon = EditorIcons.Icon(EditorIcons.OfComponent(saved.Type));
        icon.Classes.Add("entity-icon");
        icon.Margin = new Thickness(2, 0, 6, 0);
        icon.Visibility = icon.Glyph.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        DockPanel.SetDock(icon, Dock.Left);
        header.Add(_fold);
        header.Add(icon);
        header.Add(menu);
        header.Add(_open);
        header.Add(_name);
        header.PointerDown += (_, e) =>
        {
            if (e.Button == PointerButton.Right)
            {
                e.Handled = true;
                ShowMenu(header, e.Position);
            }
        };
        StackPanel body = new() { Spacing = 4 };
        body.Classes.Add("component");
        _fields.Classes.Add("component-fields");
        body.Add(header);
        _requiredBy.Classes.Add("placeholder");
        _notices.Add(_requiredBy);
        body.Add(_notices);
        body.Add(_fields);
        // A character's animation, previewed in the scene (ADR 0161): one entity's.
        if (inspector.Entities.Count <= 1 && saved.Name is "Crucible.Animation.Animator" or "Crucible.Render2D.SpriteAnimator")
        {
            Preview = new AnimationPreviewStrip(inspector.Shell, inspector.Entity);
            body.Add(Preview);
        }
        AddChild(body);
        // A custom inspector draws one entity's: with several, the fields are shown as generated.
        if (inspector.Entities.Count <= 1 && inspector.Shell.ComponentDrawer(saved.Type) is { } registration)
        {
            DrawerHost host = new(this, saved.Type.Name, [], saved.Fields, () => _value,
                (value, title) =>
                {
                    Shell.SetComponent(Entity, Component, value, title);
                    Update();
                }, Overridden);
            IDrawerInstance? drawer = null;
            UIElement? built = null;
            if (inspector.Shell.GuardDrawer(registration, "Build", () =>
                {
                    drawer = registration.Create(host);
                    built = drawer.Build();
                }) && built is not null)
            {
                _registration = registration;
                _host = host;
                _drawer = drawer;
                _fields.Add(built);
                return;
            }
        }
        InspectorSection? section = null; // the one fields go in now (ADR 0189)
        foreach (SerializedField field in saved.Fields)
        {
            if (field.Section is { } name)
            {
                section = new InspectorSection(name);
                _sections.Add(section);
                _fields.Add(section);
            }
            if (field.Header is { } heading)
            {
                Label label = new(heading);
                label.Classes.Add("field-header");
                Place(label);
            }
            FieldEditor editor = new(this, field, field.Label ?? InspectorPanel.Pretty(field.Name), [field.Name]);
            _editors.Add(editor);
            Place(editor);
            Label held = new("") { Visibility = Visibility.Collapsed, Margin = new Thickness(12, 0, 0, 2) };
            held.Classes.Add("placeholder");
            _heldNotes[field.Name] = held;
            Place(held);
        }
        if (saved.Fields.Count == 0)
        {
            Label tag = new("No fields");
            tag.Classes.Add("placeholder");
            _fields.Add(tag);
        }

        void Place(UIElement element)
        {
            if (section is null)
            {
                _fields.Add(element);
            }
            else
            {
                section.Add(element);
            }
        }
    }

    /// <summary>The component's name (its type's full name).</summary>
    public string Component => _saved.Name;

    /// <summary>The animation preview under an Animator or SpriteAnimator (ADR 0161); null under others.</summary>
    public AnimationPreviewStrip? Preview { get; }

    /// <summary>Its fields' generated editors: its own, or those its drawer placed.</summary>
    public IReadOnlyList<FieldEditor> Editors => _host?.Defaults ?? _editors;

    /// <summary>Whether a custom inspector (ADR 0126) draws it.</summary>
    public bool HasDrawer => _drawer is not null;

    /// <summary>Its folding sections (ADR 0189).</summary>
    internal IReadOnlyList<InspectorSection> Folds => _host?.Sections ?? _sections;

    // A field (or, with null, the whole component) differing from the prefab's, on an instance.
    private bool Overridden(string? field)
    {
        if (!InPrefab)
        {
            return false;
        }
        if (PrefabValue is not JsonObject prefab)
        {
            return true; // added on the instance
        }
        return field is null
            ? !JsonNode.DeepEquals(_value, prefab)
            : !JsonNode.DeepEquals((_value as JsonObject)?[field], prefab[field]);
    }

    internal Shell Shell => _inspector.Shell;

    internal Entity Entity => _inspector.Entity;

    /// <summary>The prefab's value of this component, for an instance's entity; null otherwise or if the prefab hasn't it.</summary>
    internal JsonNode? PrefabValue =>
        _inspector.Prefab is { } prefab && prefab.Components.TryGetValue(Component, out JsonNode? value) ? value : null;

    internal bool InPrefab => _inspector.Prefab is not null;

    internal void Update()
    {
        Preview?.Update();
        _value = SceneIds.Read(Shell.World, Entity, Component);
        _values = _inspector.Entities.Count > 1
            ? [.. _inspector.Entities.Select(entity => Shell.World.IsAlive(entity) ? SceneIds.Read(Shell.World, entity, Component) : null)]
            : [];
        IReadOnlyList<(string Id, string Title)> editors = Shell.EditorsFor(Entity, Component);
        _open.Visibility = editors.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _open.ToolTip = editors.Count == 1 ? Shell.OpenText(editors[0].Title) : "Open…";
        JsonObject? prefab = PrefabValue as JsonObject;
        bool added = InPrefab && PrefabValue is null;
        _name.Classes.Set("overridden", added);
        if (_drawer is { } drawer && _host is { } host)
        {
            host.UpdateDefaults();
            Shell.GuardDrawer(_registration!, "Update", drawer.Update);
            UpdateRequirements();
            return;
        }
        foreach (FieldEditor editor in _editors)
        {
            JsonNode? value = (_value as JsonObject)?[editor.Field.Name];
            bool overridden = added || (prefab is not null && !JsonNode.DeepEquals(value, prefab[editor.Field.Name]));
            editor.Update(value, overridden, _values.Length > 1 ? [.. _values.Select(each => (each as JsonObject)?[editor.Field.Name])] : null);
            editor.Origin = InPrefab ? OriginOf(editor.Field.Name, overridden) : "";
        }
        UpdateRequirements();
    }

    // What's required of it and what it requires (ADR 0157), as of now: who
    // requires it (it can't be removed then), the fields they hold (not
    // editable while they hold their value), the card's warnings, the fields
    // shown only while another holds some value, and the sections with any.
    private void UpdateRequirements()
    {
        Entity entity = Entity;
        _requirers = Shell.RequirersOf(entity, _saved.Type);
        _requiredBy.Text = _requirers.Count > 0 ? $"Required by {string.Join(", ", _requirers)}" : "";
        _requiredBy.Visibility = _requirers.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        IReadOnlyList<string> warnings = Shell.WarningsOf(entity, _saved.Type);
        string shown = string.Join("\n", warnings);
        if (shown != _shownNotices)
        {
            _shownNotices = shown;
            while (_notices.Children.Count > 1)
            {
                _notices.Remove(_notices.Children[^1]);
            }
            foreach (string warning in warnings)
            {
                Label line = new(warning);
                line.Classes.Add("log-warning");
                _notices.Add(line);
            }
        }
        _notices.Visibility = _requirers.Count > 0 || warnings.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        IReadOnlyList<(string Field, JsonNode? Value, string Holder)> held = Shell.HeldOf(entity, _saved.Type);
        foreach (FieldEditor editor in Editors)
        {
            string name = editor.Field.Name;
            (string Field, JsonNode? Value, string Holder) holding = held.FirstOrDefault(each => each.Field == name);
            bool isHeld = holding.Holder is not null;
            JsonNode? value = (_value as JsonObject)?[name];
            // Held at its value, it can't be changed; held at another (a scene
            // saved before), it can, so it can be put right.
            bool locked = isHeld && JsonNode.DeepEquals(value, holding.Value);
            editor.State = locked ? editor.State | UIState.Disabled : editor.State & ~UIState.Disabled;
            if (_heldNotes.TryGetValue(name, out Label? note))
            {
                string text = !isHeld ? ""
                    : locked ? $"{Shown(holding.Value)}: held by {holding.Holder}"
                    : $"Should be {Shown(holding.Value)}: held by {holding.Holder}";
                note.Text = text;
                note.Visibility = isHeld ? Visibility.Visible : Visibility.Collapsed;
                note.Classes.Set("log-warning", isHeld && !locked);
                note.Classes.Set("placeholder", locked);
            }
            if (editor.Field.ShownWhen is { } when)
            {
                bool visible = editor.Field.ShownFor((_value as JsonObject)?[when]);
                editor.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            }
        }
        foreach (InspectorSection fold in Folds)
        {
            fold.Update();
        }
    }

    private static string Shown(JsonNode? value) =>
        value is JsonValue plain && plain.TryGetValue(out string? text) ? text : value?.ToJsonString() ?? "";

    /// <summary>Sets the value at a path inside the component (keys and list indices) and records it.</summary>
    internal void Edit(IReadOnlyList<object> path, JsonNode? value, string title)
    {
        if (_inspector.Entities.Count > 1)
        {
            // What changed from the value shown goes to each (ADR 0149): a
            // vector's one number, a list's added item; the rest of each's stays.
            JsonNode? shown = Json.Get(_value, path);
            bool same = JsonNode.DeepEquals(shown, value); // a "—" field set to the active one's value
            EditEach(path, each => same ? value?.DeepClone() : Json.Patch(shown, value, each), title);
            return;
        }
        if (_value?.DeepClone() is not JsonNode whole)
        {
            return;
        }
        if (!Json.Set(whole, path, value))
        {
            return;
        }
        Shell.SetComponent(Entity, Component, whole, title);
        Update();
    }

    /// <summary>Sets the value at a path in each selected entity's component from what it is there, as one step.</summary>
    internal void EditEach(IReadOnlyList<object> path, Func<JsonNode?, JsonNode?> change, string title)
    {
        Shell.History.BeginGroup(title);
        foreach (Entity entity in _inspector.Entities.Count > 1 ? _inspector.Entities : [Entity])
        {
            if (Shell.World.IsAlive(entity) && SceneIds.Read(Shell.World, entity, Component) is JsonNode whole &&
                Json.Set(whole, path, change(Json.Get(whole, path))))
            {
                Shell.SetComponent(entity, Component, whole, title);
            }
        }
        Shell.History.EndGroup();
        Update();
    }

    /// <summary>
    /// Adds Apply (ADR 0150) for the component, or one field of it: to the
    /// one prefab level that differs, or a submenu of each ("Apply to House",
    /// "Apply to Door"), outermost first. Levels that can't change are left out.
    /// </summary>
    internal void AddApply(Menu menu, string? field, string title)
    {
        // Applying writes prefab files and reloads the scene: the scene's alone (ADR 0151).
        if (_inspector.Prefab is not { } prefab || _inspector.Entities.Count > 1 || !Shell.IsSceneDocument)
        {
            return;
        }
        JsonNode? mine = field is null ? _value : (_value as JsonObject)?[field];
        List<(int Level, string Name)> levels = [];
        for (int level = 0; level < prefab.Levels.Count; ++level)
        {
            JsonNode? there = prefab.Levels[level].Components.GetValueOrDefault(Component);
            if (!JsonNode.DeepEquals(mine, field is null ? there : (there as JsonObject)?[field]) &&
                Shell.WritablePrefab(prefab.Levels[level].Prefab) is not null)
            {
                levels.Add((level, Shell.PrefabName(prefab.Levels[level].Prefab)));
            }
        }
        Entity entity = Entity;
        string component = Component;
        if (levels.Count == 1)
        {
            menu.Add(title, () => Shell.ApplyToPrefab(entity, component, field, levels[0].Level));
        }
        else if (levels.Count > 1)
        {
            Menu each = new();
            foreach ((int level, string name) in levels)
            {
                each.Add($"Apply to {name}", () => Shell.ApplyToPrefab(entity, component, field, level));
            }
            menu.Add(new MenuItem(title) { Submenu = each });
        }
    }

    // Where a field's value comes from, as its name's tooltip (ADR 0150):
    // the scene that overrides it, or the outermost prefab that does, when
    // instances are nested; empty when it's the prefab's own.
    private string OriginOf(string field, bool overridden)
    {
        if (overridden)
        {
            return $"Overridden in {Path.GetFileNameWithoutExtension(Shell.SceneName)}";
        }
        if (_inspector.Prefab is not { Levels.Count: > 1 } prefab)
        {
            return "";
        }
        for (int level = 0; level + 1 < prefab.Levels.Count; ++level)
        {
            JsonNode? here = (prefab.Levels[level].Components.GetValueOrDefault(Component) as JsonObject)?[field];
            JsonNode? inner = (prefab.Levels[level + 1].Components.GetValueOrDefault(Component) as JsonObject)?[field];
            if (!JsonNode.DeepEquals(here, inner))
            {
                return $"From {Shell.PrefabName(prefab.Levels[level].Prefab)}";
            }
        }
        return "";
    }

    internal void Revert(string field)
    {
        if (PrefabValue is JsonObject prefab && prefab.TryGetPropertyValue(field, out JsonNode? value))
        {
            Edit([field], value?.DeepClone(), "Revert");
        }
    }

    Shell IFieldOwner.Shell => Shell;

    Entity IFieldOwner.Entity => Entity;

    JsonNode? IFieldOwner.ValueAt(IReadOnlyList<object> path) => Json.Get(_value, path);

    void IFieldOwner.Edit(IReadOnlyList<object> path, JsonNode? value, string title) => Edit(path, value, title);

    void IFieldOwner.EditEach(IReadOnlyList<object> path, Func<JsonNode?, JsonNode?> change, string title) =>
        EditEach(path, change, title);

    bool IFieldOwner.IsSeveral => _inspector.Entities.Count > 1;

    void IFieldOwner.Revert(string field) => Revert(field);

    void IFieldOwner.AddApply(Menu menu, string field, string title) => AddApply(menu, field, title);

    // A drag (a number scrubbed, a slider, a color picked) is one undo step.
    void IFieldOwner.BeginGroup(string title) => Shell.History.BeginGroup(title);

    void IFieldOwner.EndGroup() => Shell.History.EndGroup();

    private void ShowMenu(UIElement at, Vector2? position = null)
    {
        ContextMenu menu = new();
        string component = Component;
        Entity entity = Entity;
        // Its editors (ADR 0120), each by name.
        IReadOnlyList<(string Id, string Title)> editors = Shell.EditorsFor(entity, component);
        foreach ((string id, string title) in editors)
        {
            menu.Add(Shell.OpenText(title), () => Shell.OpenEntity(entity, component, id));
        }
        if (editors.Count > 0)
        {
            menu.AddSeparator();
        }
        Entity[] all = [.. _inspector.Entities.Count > 1 ? _inspector.Entities : [entity]];
        // Not while another component requires it (ADR 0157).
        string[] requirers = [.. all.SelectMany(each => Shell.RequirersOf(each, _saved.Type)).Distinct()];
        MenuItem remove = menu.Add("Remove Component", () =>
        {
            Shell.History.BeginGroup("Remove Component");
            foreach (Entity each in all)
            {
                Shell.RemoveComponent(each, component);
            }
            Shell.History.EndGroup();
        });
        if (requirers.Length > 0)
        {
            remove.State |= UIState.Disabled;
            remove.ToolTip = $"Required by {string.Join(", ", requirers)}";
        }
        if (InPrefab && !JsonNode.DeepEquals(PrefabValue, _value))
        {
            JsonNode? prefab = PrefabValue?.DeepClone();
            menu.Add("Revert All", () =>
            {
                if (prefab is null)
                {
                    Shell.RemoveComponent(entity, component); // added to the instance: reverting removes it
                }
                else
                {
                    Shell.SetComponent(entity, component, prefab, "Revert All");
                }
            });
            AddApply(menu, null, "Apply All");
        }
        menu.Open(at, position ?? new Vector2(at.Bounds.X, at.Bounds.Bottom));
    }

    // Values at paths inside a component's JSON.
    internal static class Json
    {
        public static JsonNode? Get(JsonNode? root, IReadOnlyList<object> path)
        {
            JsonNode? node = root;
            foreach (object step in path)
            {
                node = step switch
                {
                    string key when node is JsonObject item => item[key],
                    int index when node is JsonArray list && index < list.Count => list[index],
                    _ => null,
                };
            }
            return node;
        }

        /// <summary>
        /// <paramref name="target"/> with what changed from <paramref name="shown"/>
        /// to <paramref name="edited"/> (ADR 0149): objects and lists item by
        /// item, items added or taken off the end; anything else, the edited value.
        /// </summary>
        public static JsonNode? Patch(JsonNode? shown, JsonNode? edited, JsonNode? target)
        {
            if (shown is JsonArray before && edited is JsonArray after && target is JsonArray each)
            {
                JsonArray result = (JsonArray)each.DeepClone();
                for (int i = 0; i < Math.Min(before.Count, after.Count) && i < result.Count; ++i)
                {
                    if (!JsonNode.DeepEquals(before[i], after[i]))
                    {
                        result[i] = Patch(before[i], after[i], result[i]);
                    }
                }
                for (int i = after.Count; i < before.Count && result.Count > 0; ++i)
                {
                    result.RemoveAt(result.Count - 1);
                }
                for (int i = before.Count; i < after.Count; ++i)
                {
                    result.Add(after[i]?.DeepClone());
                }
                return result;
            }
            if (shown is JsonObject was && edited is JsonObject now && target is JsonObject theirs)
            {
                JsonObject result = (JsonObject)theirs.DeepClone();
                foreach ((string key, JsonNode? value) in now)
                {
                    if (!JsonNode.DeepEquals(was[key], value))
                    {
                        result[key] = Patch(was[key], value, theirs[key]);
                    }
                }
                foreach ((string key, _) in was)
                {
                    if (!now.ContainsKey(key))
                    {
                        result.Remove(key);
                    }
                }
                return result;
            }
            return edited?.DeepClone();
        }

        public static bool Set(JsonNode root, IReadOnlyList<object> path, JsonNode? value)
        {
            if (Get(root, path.Take(path.Count - 1).ToArray()) is not { } parent)
            {
                return false;
            }
            switch (path[^1])
            {
                case string key when parent is JsonObject item:
                    item[key] = value;
                    return true;
                case int index when parent is JsonArray list && index < list.Count:
                    list[index] = value;
                    return true;
                default:
                    return false;
            }
        }
    }
}

/// <summary>What a <see cref="FieldEditor"/> edits: a component, or an asset's import settings.</summary>
internal interface IFieldOwner
{
    Shell Shell { get; }

    /// <summary>The entity whose component it edits; <see cref="Entity.Null"/> for none.</summary>
    Entity Entity { get; }

    /// <summary>The value at a path (keys and list indices), as shown: another field's, for pickers that depend on it.</summary>
    JsonNode? ValueAt(IReadOnlyList<object> path);

    /// <summary>Sets the value at a path (keys and list indices).</summary>
    void Edit(IReadOnlyList<object> path, JsonNode? value, string title);

    /// <summary>Sets the value at a path from what it is, in each entity edited (ADR 0149); one undo step.</summary>
    void EditEach(IReadOnlyList<object> path, Func<JsonNode?, JsonNode?> change, string title);

    /// <summary>Whether it edits several entities at once (ADR 0149).</summary>
    bool IsSeveral { get; }

    /// <summary>A top-level field back to its reference value (the prefab's, the applied settings').</summary>
    void Revert(string field);

    /// <summary>Adds Apply for a field to its menu, where the owner has prefab levels to apply to (ADR 0150).</summary>
    void AddApply(Menu menu, string field, string title)
    {
    }

    void BeginGroup(string title);

    void EndGroup();
}

/// <summary>
/// An asset's import settings in the inspector (ADR 0087): a
/// <see cref="FieldEditor"/> for each field of its importer's settings,
/// edits held until Apply, which saves the sidecar and imports it again, or
/// Revert, which drops them. Fields that differ from the applied settings
/// are marked, with Revert in their right-click menu.
/// </summary>
public sealed class ImportSettingsSection : UIElement, IFieldOwner
{
    private readonly InspectorPanel _inspector;
    private readonly List<FieldEditor> _editors = [];
    private readonly Button _apply = new("Apply");
    private readonly Button _revert = new("Revert");
    private JsonObject _applied;
    private JsonObject _edited;
    private readonly Dictionary<FieldEditor, object[]> _paths = []; // an extension's fields (ADR 0156)

    internal ImportSettingsSection(InspectorPanel inspector, AssetId asset, IReadOnlyList<SerializedField> fields,
        JsonObject applied, IReadOnlyList<ImportExtension>? extensions = null)
    {
        _inspector = inspector;
        Asset = asset;
        _applied = applied;
        _edited = (JsonObject)applied.DeepClone();
        Label title = new("Import Settings") { VerticalAlignment = VerticalAlignment.Center };
        title.Classes.Add("component-title");
        DockPanel header = new();
        header.Classes.Add("component-header");
        header.Add(title);
        StackPanel list = new() { Spacing = 3 };
        list.Classes.Add("component-fields");
        foreach (SerializedField field in fields)
        {
            if (field.Header is { } heading)
            {
                Label label = new(heading);
                label.Classes.Add("field-header");
                list.Add(label);
            }
            FieldEditor editor = new(this, field, field.Label ?? InspectorPanel.Pretty(field.Name), [field.Name]);
            _editors.Add(editor);
            list.Add(editor);
        }
        if (fields.Count == 0)
        {
            Label tag = new("No fields");
            tag.Classes.Add("placeholder");
            list.Add(tag);
        }
        // Each plugin's import extension (ADR 0156): its fields under its
        // name, kept in the sidecar under Extensions.
        foreach (ImportExtension extension in extensions ?? [])
        {
            Label heading = new(extension.Name);
            heading.Classes.Add("field-header");
            list.Add(heading);
            ExtensionFields owner = new(this, extension.Name);
            foreach (SerializedField field in extension.SettingsFields)
            {
                FieldEditor editor = new(owner, field, field.Label ?? InspectorPanel.Pretty(field.Name),
                    ["Extensions", extension.Name, field.Name]);
                _editors.Add(editor);
                _paths[editor] = ["Extensions", extension.Name, field.Name];
                list.Add(editor);
            }
        }
        _apply.Clicked += _ => Apply();
        _revert.Clicked += _ => Revert();
        StackPanel buttons = new()
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            HorizontalAlignment = HorizontalAlignment.End,
        };
        buttons.Add(_revert);
        buttons.Add(_apply);
        StackPanel body = new() { Spacing = 4 };
        body.Classes.Add("component");
        body.Add(header);
        body.Add(list);
        // Each editor opening it (ADR 0139): "Open in Sprite Sheet Editor"
        // on a texture, while the SpriteSheets plugin is on.
        if (inspector.Shell.Database?.Find(asset) is { } entry)
        {
            foreach ((string id, string editorTitle) in inspector.Shell.EditorsFor(entry))
            {
                Button open = new(Shell.OpenText(editorTitle)) { HorizontalAlignment = HorizontalAlignment.Start };
                open.Clicked += _ => Shell.OpenAsset(entry, id);
                _openButtons.Add(open);
                body.Add(open);
            }
        }
        body.Add(buttons);
        AddChild(body);
    }

    public AssetId Asset { get; }

    public IReadOnlyList<FieldEditor> Editors => _editors;

    /// <summary>Whether there are edits not yet applied.</summary>
    public bool HasChanges => !JsonNode.DeepEquals(_edited, _applied);

    public Button ApplyButton => _apply;

    public Button RevertButton => _revert;

    /// <summary>"Open in …" for each editor opening the asset (ADR 0139).</summary>
    public IReadOnlyList<Button> OpenButtons => _openButtons;

    private readonly List<Button> _openButtons = [];

    internal Shell Shell => _inspector.Shell;

    /// <summary>Saves the edits to the sidecar and imports the asset with them.</summary>
    public void Apply()
    {
        if (HasChanges)
        {
            Shell.ApplyImportSettings(Asset, (JsonObject)_edited.DeepClone());
        }
    }

    /// <summary>Drops the edits.</summary>
    public void Revert()
    {
        _edited = (JsonObject)_applied.DeepClone();
        Update();
    }

    // The applied settings read again (the assets changed: applied here, or
    // the sidecar edited by hand); edits not yet applied are kept.
    internal void Reload(JsonObject? applied)
    {
        if (applied is null || JsonNode.DeepEquals(applied, _applied))
        {
            return;
        }
        bool changed = HasChanges;
        _applied = applied;
        if (!changed)
        {
            _edited = (JsonObject)applied.DeepClone();
        }
    }

    internal void Update()
    {
        foreach (FieldEditor editor in _editors)
        {
            object[] path = _paths.GetValueOrDefault(editor) ?? [editor.Field.Name];
            JsonNode? value = ComponentSection.Json.Get(_edited, path);
            editor.Update(value, !JsonNode.DeepEquals(value, ComponentSection.Json.Get(_applied, path)));
        }
        UIState disabled = HasChanges ? 0 : UIState.Disabled;
        _apply.State = (_apply.State & ~UIState.Disabled) | disabled;
        _revert.State = (_revert.State & ~UIState.Disabled) | disabled;
    }

    Shell IFieldOwner.Shell => Shell;

    Entity IFieldOwner.Entity => Entity.Null;

    JsonNode? IFieldOwner.ValueAt(IReadOnlyList<object> path) => ComponentSection.Json.Get(_edited, path);

    void IFieldOwner.Edit(IReadOnlyList<object> path, JsonNode? value, string title)
    {
        if (ComponentSection.Json.Set(_edited, path, value))
        {
            Update();
        }
    }

    void IFieldOwner.EditEach(IReadOnlyList<object> path, Func<JsonNode?, JsonNode?> change, string title) =>
        ((IFieldOwner)this).Edit(path, change(ComponentSection.Json.Get(_edited, path)), title);

    bool IFieldOwner.IsSeveral => false;

    void IFieldOwner.Revert(string field)
    {
        _edited[field] = _applied[field]?.DeepClone();
        Update();
    }

    // A field at a path back to the applied settings' value.
    internal void RevertAt(IReadOnlyList<object> path)
    {
        ComponentSection.Json.Set(_edited, path, ComponentSection.Json.Get(_applied, path)?.DeepClone());
        Update();
    }

    // Edits aren't undo steps until applied: nothing to group.
    void IFieldOwner.BeginGroup(string title)
    {
    }

    void IFieldOwner.EndGroup()
    {
    }
}

// An import extension's fields in the section (ADR 0156): as the section's
// own, but a field reverted is the extension's.
internal sealed class ExtensionFields(ImportSettingsSection section, string extension) : IFieldOwner
{
    private IFieldOwner Section => section;

    Shell IFieldOwner.Shell => Section.Shell;

    Entity IFieldOwner.Entity => Entity.Null;

    JsonNode? IFieldOwner.ValueAt(IReadOnlyList<object> path) => Section.ValueAt(path);

    void IFieldOwner.Edit(IReadOnlyList<object> path, JsonNode? value, string title) => Section.Edit(path, value, title);

    void IFieldOwner.EditEach(IReadOnlyList<object> path, Func<JsonNode?, JsonNode?> change, string title) =>
        Section.EditEach(path, change, title);

    bool IFieldOwner.IsSeveral => false;

    void IFieldOwner.Revert(string field) => section.RevertAt(["Extensions", extension, field]);

    void IFieldOwner.BeginGroup(string title)
    {
    }

    void IFieldOwner.EndGroup()
    {
    }
}

/// <summary>
/// One field's editor (ADR 0069), chosen by its kind: a toggle, number
/// fields (with a slider for a range), text, a drop-down for an enum, an
/// asset, or an entity, a row of numbers for vectors, angles in degrees for
/// a rotation, a swatch for a color, and foldouts for nested types and
/// lists (which add and remove items at the end). Dictionaries are shown,
/// not edited. Marked <c>overridden</c> where a prefab instance differs from
/// its prefab; its tooltip shows in the status bar while the pointer is on it.
/// </summary>
public sealed class FieldEditor : UIElement
{
    private float _nameWidth = EditorSettings.DefaultInspectorNameWidth;
    private InspectorPanel? _panel; // the Inspector it's in, whose name width it follows

    private readonly IFieldOwner _section;

    // For ProjectSettingsChecks.
    internal IFieldOwner Owner => _section;
    private readonly object[] _path;
    private readonly string _label;
    private readonly Label _name;
    private readonly DockPanel _row = new();
    private readonly StackPanel _children = new() { Spacing = 3, Margin = new Thickness(12, 0, 0, 0) };
    private Action<JsonNode?>? _show; // puts a value into the controls
    private readonly List<FieldEditor> _items = [];
    private int _itemCount = -1;
    private bool _grouped; // an undo group is open for a drag
    private Quaternion _shownRotation = new(float.NaN, 0, 0, 0);
    private JsonNode? _value;
    private JsonNode?[]? _all; // every selected entity's value, with several (ADR 0149)
    // A custom inspector (ADR 0126) for its type or its [Drawer] name.
    private readonly DrawerHost? _host;
    private readonly IDrawerInstance? _drawer;
    private readonly DrawerRegistration? _registration;

    internal FieldEditor(IFieldOwner section, SerializedField field, string label, object[] path)
    {
        _section = section;
        Field = field;
        _label = label;
        _path = path;
        // Long names end in "…" within the column, the whole name their
        // tooltip; the column's edge drags its width (ADR 0130).
        _name = new Label(label) { VerticalAlignment = VerticalAlignment.Center, Width = _nameWidth, Trimming = TextTrimming.End };
        _name.Classes.Add("field-name");
        DockPanel.SetDock(_name, Dock.Left);
        _row.Add(_name);
        NameGrip grip = new(this);
        DockPanel.SetDock(grip, Dock.Left);
        _row.Add(grip);
        StackPanel all = new() { Spacing = 3 };
        all.Add(_row);
        all.Add(_children);
        AddChild(all);
        if (section.Shell.FieldDrawer(field) is { } registration)
        {
            DrawerHost host = new(section, label, path, field.Kind == FieldKind.Serialized ? field.Fields : [], () => _value,
                (value, title) => _section.Edit(_path, value, title), _ => IsOverridden);
            IDrawerInstance? drawer = null;
            UIElement? built = null;
            if (section.Shell.GuardDrawer(registration, "Build", () =>
                {
                    drawer = registration.Create(host);
                    built = drawer.Build();
                }) && built is not null)
            {
                _registration = registration;
                _host = host;
                _drawer = drawer;
                Add(built);
            }
        }
        if (_drawer is null)
        {
            Build();
        }
        PointerEnter += (_, _) =>
        {
            if (Field.Tooltip is { } tooltip)
            {
                _section.Shell.Status(tooltip);
            }
        };
        _name.PointerDown += (_, e) =>
        {
            if (e.Button == PointerButton.Right && IsOverridden && _path.Length == 1)
            {
                e.Handled = true;
                ContextMenu menu = new();
                menu.Add("Revert", () => _section.Revert(Field.Name));
                _section.AddApply(menu, Field.Name, "Apply to Prefab");
                menu.Open(_name, e.Position);
            }
        };
    }

    public SerializedField Field { get; }

    /// <summary>Whether a custom inspector (ADR 0126) draws it.</summary>
    public bool HasDrawer => _drawer is not null;

    /// <summary>Whether a prefab instance's value differs from its prefab's (class <c>overridden</c>).</summary>
    public bool IsOverridden { get; private set; }

    /// <summary>Where a prefab instance's value comes from, as its name's tooltip: "Overridden in Level", "From House" (ADR 0150).</summary>
    public string Origin
    {
        get => _name.ToolTip;
        set => _name.ToolTip = value;
    }

    /// <summary>Whether its name is marked as needing attention (class <c>field-warning</c>): a Collider's model without its collision.</summary>
    public bool Warns
    {
        get => _name.Classes.Contains("field-warning");
        set => _name.Classes.Set("field-warning", value);
    }

    /// <summary>The value shown, as JSON.</summary>
    public JsonNode? Value => _value;

    /// <summary>Whether the selected entities' values differ (ADR 0149): it shows "—" (class <c>mixed</c>).</summary>
    public bool IsMixed => _all is { Length: > 1 } all && all.Any(each => !JsonNode.DeepEquals(each, all[0]));

    // Whether they differ at one item of a list (a vector's number).
    private bool IsMixedAt(int index) =>
        _all is { Length: > 1 } all && all.Any(each => !JsonNode.DeepEquals(ItemOf(each, index), ItemOf(all[0], index)));

    private static JsonNode? ItemOf(JsonNode? value, int index) => value is JsonArray list && index < list.Count ? list[index] : null;

    /// <summary>The controls in the row: number fields, a toggle, a drop-down, a swatch.</summary>
    public IEnumerable<UIElement> Controls => _row.Children.Where(child => child != _name);

    // An overridden row's bar, in the margin left of its name, down its own
    // line (not its nested fields'), so overrides read at a glance.
    protected override void OnDraw(Canvas canvas)
    {
        if (IsOverridden)
        {
            canvas.FillRect(new Vector2(-6, 0), new Vector2(2, _row.ActualSize.Y), Shell.ThemeColor("override"), 1);
        }
    }

    /// <summary>The editors inside it: a nested type's fields, or a list's items.</summary>
    public IReadOnlyList<FieldEditor> Nested => [.. _children.Children.OfType<FieldEditor>()];

    internal void Update(JsonNode? value, bool overridden, JsonNode?[]? all = null)
    {
        _value = value;
        _all = all;
        _name.Classes.Set("mixed", IsMixed);
        if (IsOverridden != overridden)
        {
            InvalidateVisual(); // its edge bar
        }
        IsOverridden = overridden;
        Classes.Set("overridden", overridden);
        _name.Classes.Set("overridden", overridden);
        if (_drawer is { } drawer && _host is { } host)
        {
            host.UpdateDefaults();
            _section.Shell.GuardDrawer(_registration!, "Update", drawer.Update);
            return;
        }
        _show?.Invoke(value);
        if (Field.Kind is FieldKind.Serialized)
        {
            JsonObject? item = value as JsonObject;
            for (int i = 0; i < _items.Count; ++i)
            {
                string name = _items[i].Field.Name;
                _items[i].Update(item?[name], overridden, all?.Select(each => (each as JsonObject)?[name]).ToArray());
            }
        }
        else if (Field.Kind is FieldKind.List or FieldKind.Array or FieldKind.FixedArray)
        {
            JsonArray? list = value as JsonArray;
            if ((list?.Count ?? 0) != _itemCount)
            {
                BuildItems(list?.Count ?? 0);
            }
            for (int i = 0; i < _items.Count; ++i)
            {
                int index = i;
                _items[i].Update(list![i], overridden, all?.Select(each => ItemOf(each, index)).ToArray());
            }
        }
    }

    private void Commit(JsonNode? value, string? title = null) => _section.Edit(_path, value, title ?? $"Edit {_label}");

    // A drag (a number scrubbed, a slider, a color picked) is one edit.
    private void BeginDrag()
    {
        if (!_grouped)
        {
            _grouped = true;
            _section.BeginGroup($"Edit {_label}");
        }
    }

    private void EndDrag()
    {
        if (_grouped)
        {
            _grouped = false;
            _section.EndGroup();
        }
    }

    protected override void OnAttached(UIRoot root)
    {
        for (UIElement? at = Parent; at is not null; at = at.Parent)
        {
            if (at is InspectorPanel panel)
            {
                _panel = panel;
                panel.Track(this, true);
                break;
            }
        }
    }

    protected override void OnDetached(UIRoot root)
    {
        EndDrag();
        _panel?.Track(this, false);
        _panel = null;
    }

    /// <summary>Its name column's width: the Inspector's (ADR 0130), or the default elsewhere.</summary>
    internal float NameWidth
    {
        get => _nameWidth;
        set
        {
            _nameWidth = value;
            _name.Width = CurveField.Holds(Field) && _drawer is null ? float.NaN : value;
            foreach (MatrixRow row in _children.Children.OfType<MatrixRow>())
            {
                row.Indent(value);
            }
        }
    }

    // Its name column's edge dragged: the Inspector's name width follows.
    internal void DragName(float width)
    {
        if (_panel is not null)
        {
            _panel.NameWidth = width;
        }
    }

    private void Add(UIElement control) => _row.Add(control);

    private void Build()
    {
        switch (Field.Kind)
        {
            case FieldKind.Boolean:
                {
                    Toggle toggle = new() { VerticalAlignment = VerticalAlignment.Center };
                    bool showing = false;
                    toggle.Changed += t =>
                    {
                        if (!showing)
                        {
                            Commit(JsonValue.Create(t.IsOn));
                        }
                    };
                    Add(toggle);
                    _show = value =>
                    {
                        showing = true;
                        // Mixed: off, so a click turns them all on.
                        toggle.IsOn = !IsMixed && value?.GetValueKind() == System.Text.Json.JsonValueKind.True;
                        toggle.Classes.Set("mixed", IsMixed);
                        showing = false;
                    };
                    break;
                }
            case FieldKind.UInt32 when Field.IsLayers:
                {
                    // A layer mask, by the project's layer names (ADR 0075).
                    LayerMaskField mask = new()
                    {
                        LayerNames = _section.Shell.Project?.PhysicsLayers ?? [],
                        VerticalAlignment = VerticalAlignment.Center,
                    };
                    bool showing = false;
                    mask.MaskChanged += m =>
                    {
                        if (!showing)
                        {
                            Commit(JsonValue.Create(m.Mask));
                        }
                    };
                    Add(mask);
                    _show = value =>
                    {
                        showing = true;
                        mask.Mask = value is JsonValue v && v.TryGetValue(out uint bits) ? bits : 0;
                        showing = false;
                    };
                    break;
                }
            case FieldKind.Int32 when Field.MeshOf is not null:
                MeshChoice(Field.MeshOf);
                break;
            case FieldKind.UInt32 when Field.IsBoneName:
                NameChoice(BoneNames, "No Animator above it");
                break;
            case FieldKind.UInt32 when Field.IsAnimationWindowName:
                NameChoice(() => _section.Shell.Database?.AnimationWindowNames() ?? [], null);
                break;
            case FieldKind.UInt32 when Field.IsSortingLayer:
                SortingLayerChoice();
                break;
            case FieldKind.Byte or FieldKind.SByte or FieldKind.Int16 or FieldKind.UInt16 or FieldKind.Int32
                or FieldKind.UInt32 or FieldKind.Int64 or FieldKind.UInt64 or FieldKind.Single or FieldKind.Double:
                {
                    bool whole = Field.Kind is not (FieldKind.Single or FieldKind.Double);
                    (double min, double max) = Limits(Field.Kind);
                    if (Field.HasRange)
                    {
                        min = Math.Max(min, Field.Min);
                        max = Math.Min(max, Field.Max);
                    }
                    NumberField number = Number(whole ? 1 : 0.01, min, max, value => Commit(Number(value, whole)));
                    Slider? slider = null;
                    if (Field.ShowsSlider)
                    {
                        slider = new Slider
                        {
                            // As wide as the room left, not the theme's fixed width.
                            Minimum = (float)min,
                            Maximum = (float)max,
                            Step = whole ? 1 : 0,
                            MinWidth = 60,
                            Width = float.NaN,
                            VerticalAlignment = VerticalAlignment.Center,
                        };
                        bool showing = false;
                        slider.ValueChanged += s =>
                        {
                            if (!showing)
                            {
                                if ((s.State & UIState.Pressed) != 0)
                                {
                                    BeginDrag();
                                }
                                Commit(Number(s.Value, whole));
                            }
                        };
                        slider.PointerUp += (_, _) => EndDrag();
                        number.Width = 64;
                        DockPanel.SetDock(number, Dock.Right);
                        Add(number);
                        Add(slider);
                        _show = value =>
                        {
                            double shown = value is JsonValue v && v.TryGetValue(out double d) ? d : 0;
                            if (!number.IsFocused)
                            {
                                number.IsMixed = IsMixed;
                                number.Value = shown;
                            }
                            showing = true;
                            slider.Value = (float)shown;
                            showing = false;
                        };
                    }
                    else
                    {
                        Add(number);
                        _show = value =>
                        {
                            if (!number.IsFocused)
                            {
                                number.IsMixed = IsMixed;
                                number.Value = value is JsonValue v && v.TryGetValue(out double d) ? d : 0;
                            }
                        };
                    }
                    break;
                }
            case FieldKind.String or FieldKind.Guid:
                {
                    TextField text = new() { VerticalAlignment = VerticalAlignment.Center };
                    text.Committed += t =>
                    {
                        if (Field.Kind == FieldKind.Guid && !Guid.TryParse(t.Text, out _))
                        {
                            return; // shown again from the value next frame
                        }
                        Commit(JsonValue.Create(t.Text));
                    };
                    Add(text);
                    _show = value =>
                    {
                        if (!text.IsFocused)
                        {
                            text.Text = IsMixed ? "—" : value is JsonValue v && v.TryGetValue(out string? s) ? s : "";
                        }
                    };
                    break;
                }
            case FieldKind.Enum:
                Choice([.. Field.EnumNames], [.. Field.EnumNames], value => value is JsonValue v && v.TryGetValue(out string? s) ? s : "");
                break;
            case FieldKind.AssetId:
                Choice(AssetChoices, value => value is JsonValue v && v.TryGetValue(out string? s) ? s : "");
                break;
            case FieldKind.Entity:
                {
                    Choice(EntityChoices, value => value is JsonValue v && v.TryGetValue(out string? s) ? s : "");
                    break;
                }
            case FieldKind.Vector2 or FieldKind.Vector3 or FieldKind.Vector4 when Field.IsColor:
                {
                    ColorField color = new() { HasAlpha = Field.Kind == FieldKind.Vector4, MinWidth = 64 };
                    bool showing = false;
                    color.ColorChanged += c =>
                    {
                        if (showing)
                        {
                            return;
                        }
                        if (c.Picker.IsOpen)
                        {
                            BeginDrag();
                        }
                        Vector4 v = c.Color;
                        Commit(Floats(Field.Kind == FieldKind.Vector4 ? [v.X, v.Y, v.Z, v.W] : [v.X, v.Y, v.Z]));
                    };
                    color.Picker.Closed += _ => EndDrag();
                    Add(color);
                    _show = value =>
                    {
                        float[] f = ReadFloats(value, Field.Kind == FieldKind.Vector4 ? 4 : 3);
                        showing = true;
                        color.Color = new Vector4(f[0], f[1], f[2], f.Length > 3 ? f[3] : 1);
                        color.Classes.Set("mixed", IsMixed);
                        showing = false;
                    };
                    break;
                }
            case FieldKind.Vector2 or FieldKind.Vector3 or FieldKind.Vector4:
                Numbers(Field.Kind == FieldKind.Vector2 ? 2 : Field.Kind == FieldKind.Vector3 ? 3 : 4);
                break;
            case FieldKind.Quaternion:
                Rotation();
                break;
            case FieldKind.Matrix4x4:
                {
                    Label note = new("Matrix") { VerticalAlignment = VerticalAlignment.Center };
                    note.Classes.Add("placeholder");
                    Add(note);
                    for (int row = 0; row < 4; ++row)
                    {
                        _children.Add(new MatrixRow(this, row));
                    }
                    break;
                }
            case FieldKind.Nullable:
                {
                    Toggle has = new() { VerticalAlignment = VerticalAlignment.Center };
                    bool showing = false;
                    has.Changed += t =>
                    {
                        if (!showing)
                        {
                            Commit(t.IsOn ? DefaultJson(Field.Element!) : null);
                        }
                    };
                    DockPanel.SetDock(has, Dock.Left);
                    Add(has);
                    FieldEditor inner = new(_section, Field.Element!, "Value", _path);
                    _children.Add(inner);
                    _show = value =>
                    {
                        showing = true;
                        has.IsOn = value is not null;
                        showing = false;
                        inner.Visibility = value is null ? Visibility.Collapsed : Visibility.Visible;
                        if (value is not null)
                        {
                            inner.Update(value, IsOverridden, _all);
                        }
                    };
                    break;
                }
            case FieldKind.Serialized when CurveField.Holds(Field):
                {
                    CurveField curve = new([(Field, _label)], named: false);
                    _name.Width = float.NaN; // nothing's beside it
                    curve.Changed += (_, value) =>
                    {
                        if (curve.IsDragging)
                        {
                            BeginDrag();
                        }
                        Commit(value);
                    };
                    _children.Add(curve);
                    _show = value =>
                    {
                        if (!curve.IsDragging)
                        {
                            EndDrag();
                        }
                        curve.Show(0, value, false);
                    };
                    break;
                }
            case FieldKind.Serialized:
                {
                    Fold();
                    foreach (SerializedField field in Field.Fields)
                    {
                        FieldEditor editor = new(_section, field, field.Label ?? InspectorPanel.Pretty(field.Name), [.. _path, field.Name]);
                        _items.Add(editor);
                        _children.Add(editor);
                    }
                    break;
                }
            case FieldKind.List or FieldKind.Array:
                {
                    Label count = new() { VerticalAlignment = VerticalAlignment.Center };
                    count.Classes.Add("placeholder");
                    Button add = new("+"), remove = new("−");
                    add.Classes.Add("tool");
                    remove.Classes.Add("tool");
                    add.Clicked += _ =>
                    {
                        JsonArray list = _value?.DeepClone() as JsonArray ?? [];
                        list.Add(DefaultJson(Field.Element!));
                        Commit(list, $"Add to {_label}");
                    };
                    remove.Clicked += _ =>
                    {
                        if (_value?.DeepClone() is JsonArray { Count: > 0 } list)
                        {
                            list.RemoveAt(list.Count - 1);
                            Commit(list, $"Remove from {_label}");
                        }
                    };
                    DockPanel.SetDock(remove, Dock.Right);
                    DockPanel.SetDock(add, Dock.Right);
                    Add(remove);
                    Add(add);
                    Add(count);
                    _show = value => count.Text = _all is { Length: > 1 } all && all.Select(each => (each as JsonArray)?.Count ?? 0).Distinct().Count() > 1
                        ? "— items"
                        : $"{(value as JsonArray)?.Count ?? 0} items";
                    break;
                }
            case FieldKind.FixedArray:
                {
                    // Its items, always all of them: nothing to add or remove.
                    Label count = new($"{Field.FixedLength} items") { VerticalAlignment = VerticalAlignment.Center };
                    count.Classes.Add("placeholder");
                    Add(count);
                    break;
                }
            case FieldKind.Dictionary:
                {
                    Label count = new() { VerticalAlignment = VerticalAlignment.Center };
                    count.Classes.Add("placeholder");
                    Add(count);
                    StackPanel entries = new() { Spacing = 2 };
                    _children.Add(entries);
                    string shown = "";
                    _show = value =>
                    {
                        JsonObject? map = value as JsonObject;
                        count.Text = $"{map?.Count ?? 0} entries (read-only)";
                        string text = map?.ToJsonString() ?? "";
                        if (text == shown)
                        {
                            return;
                        }
                        shown = text;
                        entries.Clear();
                        foreach ((string key, JsonNode? entry) in map ?? [])
                        {
                            entries.Add(new Label($"{key}: {entry?.ToJsonString()}") { Wrap = true });
                        }
                    };
                    break;
                }
        }
    }

    private void Fold()
    {
        IconButton fold = new("chevron-down", "Fold");
        fold.Clicked += _ =>
        {
            _children.Visibility = _children.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            bool shown = _children.Visibility == Visibility.Visible;
            fold.Shows = shown ? "chevron-down" : "chevron-right";
            fold.ToolTip = shown ? "Fold" : "Unfold";
        };
        DockPanel.SetDock(fold, Dock.Left);
        Add(fold);
    }

    private void BuildItems(int count)
    {
        _itemCount = count;
        foreach (FieldEditor item in _items)
        {
            _children.Remove(item);
        }
        _items.Clear();
        for (int i = 0; i < count; ++i)
        {
            FieldEditor item = new(_section, Field.Element!, $"{i}", [.. _path, i]);
            _items.Add(item);
            _children.Add(item);
        }
    }

    // A drop-down of labels standing for JSON strings ("" for null).
    // A drop-down whose choices are read again each time it opens (ADR
    // 0089): what's there now, and the value it holds even if it no longer
    // qualifies, so nothing set is hidden.
    private void Choice(Func<string, (string Label, string Value)[]> choices, Func<JsonNode?, string> current)
    {
        ComboBox box = new() { VerticalAlignment = VerticalAlignment.Center };
        string[] values = [];
        bool showing = false;
        void Refresh()
        {
            (string Label, string Value)[] found = choices(current(_value));
            values = [.. found.Select(choice => choice.Value)];
            showing = true;
            box.Options = [.. found.Select(choice => choice.Label)];
            box.SelectedIndex = Array.IndexOf(values, current(_value));
            showing = false;
        }
        box.Opening += _ => Refresh();
        box.SelectionChanged += b =>
        {
            if (!showing && b.SelectedIndex >= 0)
            {
                string chosen = values[b.SelectedIndex];
                Commit(chosen.Length == 0 ? null : JsonValue.Create(chosen));
            }
        };
        Add(box);
        Refresh();
        _show = value =>
        {
            if (!IsMixed && Array.IndexOf(values, current(value)) < 0)
            {
                Refresh(); // set elsewhere (undo, a drop): its label, too
            }
            showing = true;
            box.IsMixed = IsMixed;
            box.SelectedIndex = Array.IndexOf(values, current(value));
            showing = false;
        };
    }

    // An asset field's choices: None, then the assets of the kinds it
    // accepts (any, without a hint), a model's sub-assets after it.
    private (string Label, string Value)[] AssetChoices(string held)
    {
        if (_section.Shell.Database is not { } database)
        {
            return [("None", "")];
        }
        IReadOnlyList<string> kinds = Field.AssetKinds;
        bool Accepts(AssetEntry asset) =>
            (kinds.Count == 0 || kinds.Contains(database.KindOf(asset.Id))) &&
            (!Field.NeedsSkeleton || database.HasSkeleton(asset.Id)) &&
            (Field.MaterialFor is not { } use || database.IsMaterialFor(asset.Id, use));
        List<(string, string)> found = [("None", "")];
        foreach (AssetEntry asset in database.Assets)
        {
            if (Accepts(asset) || asset.Id.ToString() == held)
            {
                found.Add((asset.Path, asset.Id.ToString()));
            }
            // Its sub-assets (a model's clips, ADR 0078) after it.
            foreach (AssetEntry sub in database.SubAssetsOf(asset.Id))
            {
                if (Accepts(sub) || sub.Id.ToString() == held)
                {
                    found.Add(($"{asset.Path}: {sub.SubAssetName}", sub.Id.ToString()));
                }
            }
        }
        return [.. found];
    }

    // An entity field's choices: None, then the scene's entities with the
    // components it needs (its own entity left out when it needs any).
    private (string Label, string Value)[] EntityChoices(string held)
    {
        World world = _section.Shell.World;
        SceneIds ids = SceneIds.Of(world);
        ComponentId[] needed =
        [
            .. Field.EntityComponents.Select(name => SavedComponents.Find(name)).OfType<SavedComponent>().Select(saved => saved.Id),
        ];
        Entity self = _section.Entity;
        return
        [
            ("None", ""),
            .. ids.Entities.Select(entity => (Entity: entity, Id: ids.TryToScene(entity, out ulong id) ? id.ToString("x16") : ""))
                .Where(item => item.Id == held || (needed.All(component => world.Has(item.Entity, component)) &&
                                                   (needed.Length == 0 || item.Entity.Value != self.Value)))
                .OrderBy(item => _section.Shell.LabelOf(item.Entity), StringComparer.Ordinal)
                .Select(item => (_section.Shell.LabelOf(item.Entity), item.Id)),
        ];
    }

    // A mesh index as the model's meshes by name (ADR 0089), the model read
    // from a field beside it: "Body (0)"; disabled until there's a model;
    // an index past its meshes shown as missing.
    private void MeshChoice(string modelField)
    {
        ComboBox box = new() { VerticalAlignment = VerticalAlignment.Center };
        object[] modelPath = [.. _path[..^1], modelField];
        string shownModel = "\0";
        int shownCount = -1;
        bool showing = false;
        void Refresh(JsonNode? value)
        {
            string model = _section.ValueAt(modelPath) is JsonValue m && m.TryGetValue(out string? text) ? text : "";
            int index = value is JsonValue v && v.TryGetValue(out int i) ? i : 0;
            IReadOnlyList<string> names = AssetId.TryParse(model, out AssetId id) && _section.Shell.Database is { } database
                ? database.MeshNamesOf(id)
                : [];
            showing = true;
            if (model.Length == 0)
            {
                box.Options = ["Choose a model first"];
                box.SelectedIndex = 0;
                box.State |= UIState.Disabled;
            }
            else
            {
                box.State &= ~UIState.Disabled;
                List<string> labels = [.. names.Select((name, n) => name.Length > 0 ? $"{name} ({n})" : $"Mesh {n}")];
                if (index >= names.Count)
                {
                    labels.Add($"Mesh {index} (missing)");
                }
                box.Options = labels;
                box.SelectedIndex = index >= names.Count ? labels.Count - 1 : index;
            }
            showing = false;
            shownModel = model;
            shownCount = names.Count;
        }
        box.Opening += _ => Refresh(_value);
        box.SelectionChanged += b =>
        {
            if (!showing && b.SelectedIndex >= 0 && b.SelectedIndex < shownCount)
            {
                Commit(JsonValue.Create(b.SelectedIndex));
            }
        };
        Add(box);
        _show = value =>
        {
            string model = _section.ValueAt(modelPath) is JsonValue m && m.TryGetValue(out string? text) ? text : "";
            int index = value is JsonValue v && v.TryGetValue(out int i) ? i : 0;
            int expected = model.Length == 0 ? 0 : Math.Min(index, shownCount); // past the meshes: the "missing" entry
            if (model != shownModel || box.SelectedIndex != expected)
            {
                Refresh(value);
            }
        };
    }

    // The bones of the nearest Animator above the entity (ADR 0096); none
    // without one, or before its skeleton is imported.
    private IReadOnlyList<string>? BoneNames()
    {
        if (!_section.Shell.HasWorld || _section.Entity.IsNull || _section.Shell.Database is not { } database)
        {
            return null;
        }
        World world = _section.Shell.World;
        for (Entity at = world.ParentOf(_section.Entity); !at.IsNull; at = world.ParentOf(at))
        {
            if (world.Has(at, Components.Of<Crucible.Animation.Animator>()))
            {
                return database.BoneNamesOf(world.Read<Crucible.Animation.Animator>(at).Skeleton);
            }
        }
        return null;
    }

    // A name hash (ADR 0096) picked by name: None (0), the names offered, and
    // one that isn't among them by its hash.
    // A sorting layer, by the project's names (ADR 0104); an index past
    // them (a layer since removed) shows as its number.
    private void SortingLayerChoice()
    {
        ComboBox box = new() { VerticalAlignment = VerticalAlignment.Center };
        bool showing = false;
        void Show(JsonNode? value)
        {
            uint current = value is JsonValue v && v.TryGetValue(out uint index) ? index : 0;
            List<string> labels = [.. (_section.Shell.Project?.SortingLayers ?? []).Select(layer => layer.Name)];
            if (labels.Count == 0)
            {
                labels.Add("Default");
            }
            if (current >= labels.Count)
            {
                labels.Add($"Layer {current} (not in the project)");
            }
            showing = true;
            box.Options = labels;
            box.SelectedIndex = (int)Math.Min(current, (uint)labels.Count - 1);
            showing = false;
        }
        box.Opening += _ => Show(_value);
        box.SelectionChanged += b =>
        {
            int layers = _section.Shell.Project?.SortingLayers.Count ?? 1;
            if (!showing && b.SelectedIndex >= 0 && b.SelectedIndex < layers)
            {
                Commit(JsonValue.Create((uint)b.SelectedIndex));
            }
        };
        Add(box);
        _show = Show;
    }

    private void NameChoice(Func<IReadOnlyList<string>?> offered, string? unavailable)
    {
        ComboBox box = new() { VerticalAlignment = VerticalAlignment.Center };
        List<uint> hashes = [];
        bool showing = false;
        void Refresh(JsonNode? value)
        {
            uint current = value is JsonValue v && v.TryGetValue(out uint hash) ? hash : 0;
            IReadOnlyList<string>? names = offered();
            showing = true;
            hashes.Clear();
            List<string> labels = ["None"];
            hashes.Add(0);
            if (names is null && unavailable is not null && current == 0)
            {
                labels[0] = unavailable;
            }
            foreach (string name in names ?? [])
            {
                labels.Add(name);
                hashes.Add(Crucible.Animation.AnimationEvent.NameOf(name));
            }
            int index = hashes.IndexOf(current);
            if (index < 0)
            {
                labels.Add($"#{current:x8} (not found)");
                hashes.Add(current);
                index = hashes.Count - 1;
            }
            box.Options = labels;
            box.SelectedIndex = index;
            showing = false;
        }
        box.Opening += _ => Refresh(_value);
        box.SelectionChanged += b =>
        {
            if (!showing && b.SelectedIndex >= 0 && b.SelectedIndex < hashes.Count)
            {
                Commit(JsonValue.Create(hashes[b.SelectedIndex]));
            }
        };
        Add(box);
        _show = value =>
        {
            uint current = value is JsonValue v && v.TryGetValue(out uint hash) ? hash : 0;
            if (box.SelectedIndex < 0 || box.SelectedIndex >= hashes.Count || hashes[box.SelectedIndex] != current)
            {
                Refresh(value);
            }
        };
    }

    private void Choice(string[] labels, string[] values, Func<JsonNode?, string> current)
    {
        ComboBox box = new() { Options = labels, VerticalAlignment = VerticalAlignment.Center };
        bool showing = false;
        box.SelectionChanged += b =>
        {
            if (!showing && b.SelectedIndex >= 0)
            {
                string chosen = values[b.SelectedIndex];
                Commit(chosen.Length == 0 && Field.Kind != FieldKind.Enum ? null : JsonValue.Create(chosen));
            }
        };
        Add(box);
        _show = value =>
        {
            showing = true;
            box.IsMixed = IsMixed;
            box.SelectedIndex = IsMixed ? -1 : Array.IndexOf(values, current(value));
            showing = false;
        };
    }

    // Number fields side by side, one per component of a JSON array of floats.
    private void Numbers(int count)
    {
        Grid row = EvenRow(count);
        NumberField[] fields = new NumberField[count];
        for (int i = 0; i < count; ++i)
        {
            int component = i;
            fields[i] = Number(0.01, double.NegativeInfinity, double.PositiveInfinity, value =>
            {
                if (_section.IsSeveral)
                {
                    // Each keeps its other numbers (ADR 0149).
                    _section.EditEach(_path, each =>
                    {
                        float[] theirs = ReadFloats(each, count);
                        theirs[component] = (float)value;
                        return Floats(theirs);
                    }, $"Edit {_label}");
                    return;
                }
                float[] floats = ReadFloats(_value, count);
                floats[component] = (float)value;
                Commit(Floats(floats));
            });
            AddAxis(row, i, fields[i], VectorAxes[i], null);
        }
        Add(row);
        _show = value =>
        {
            float[] floats = ReadFloats(value, count);
            for (int i = 0; i < count; ++i)
            {
                if (!fields[i].IsFocused)
                {
                    fields[i].IsMixed = IsMixedAt(i);
                    fields[i].Value = Math.Round(floats[i], 4);
                }
            }
        };
    }

    // A rotation as three angles in degrees (X pitch, Y yaw, Z roll), stored back as a
    // quaternion; the angles shown stay put until the rotation changes elsewhere, so
    // one edited angle doesn't make the others jump between equivalent sets.
    private void Rotation()
    {
        Grid row = EvenRow(3);
        NumberField[] fields = new NumberField[3];
        Vector3 angles = Vector3.Zero;
        for (int i = 0; i < 3; ++i)
        {
            int axis = i;
            fields[i] = Number(1, double.NegativeInfinity, double.PositiveInfinity, value =>
            {
                if (_section.IsSeveral)
                {
                    // Each keeps its other two angles (ADR 0149).
                    _section.EditEach(_path, each =>
                    {
                        float[] q = ReadFloats(each, 4);
                        Vector3 theirs = EulerDegrees(new Quaternion(q[0], q[1], q[2], q[3]));
                        theirs[axis] = (float)value;
                        Vector3 turned = theirs * (MathF.PI / 180);
                        Quaternion result = Quaternion.CreateFromYawPitchRoll(turned.Y, turned.X, turned.Z);
                        return Floats([result.X, result.Y, result.Z, result.W]);
                    }, $"Edit {_label}");
                    _shownRotation = new Quaternion(float.NaN, 0, 0, 0); // shown again from the active one's
                    return;
                }
                angles[axis] = (float)value;
                Vector3 radians = angles * (MathF.PI / 180);
                Quaternion rotation = Quaternion.CreateFromYawPitchRoll(radians.Y, radians.X, radians.Z);
                _shownRotation = rotation;
                Commit(Floats([rotation.X, rotation.Y, rotation.Z, rotation.W]));
            });
            // P, Y, R (pitch, yaw, roll) only where those are true (a hint), with which way is positive.
            AddAxis(row, i, fields[i], Field.IsYawPitchRoll ? RotationAxes[i] : VectorAxes[i],
                Field.IsYawPitchRoll ? RotationAxesTip : null);
        }
        Add(row);
        _show = value =>
        {
            float[] q = ReadFloats(value, 4);
            Quaternion rotation = new(q[0], q[1], q[2], q[3]);
            if (!(Quaternion.Dot(rotation, _shownRotation) is var dot && MathF.Abs(dot) > 0.999999f))
            {
                angles = EulerDegrees(rotation);
                _shownRotation = rotation;
            }
            bool mixed = IsMixed;
            for (int i = 0; i < 3; ++i)
            {
                if (!fields[i].IsFocused)
                {
                    fields[i].IsMixed = mixed;
                    fields[i].Value = Math.Round(angles[i], 2);
                }
            }
        };
    }

    /// <summary>A rotation's angles in degrees, as <c>Quaternion.CreateFromYawPitchRoll</c> takes them: (pitch, yaw, roll).</summary>
    public static Vector3 EulerDegrees(Quaternion q)
    {
        q = Quaternion.Normalize(q);
        // Pitch around X, between yaw around Y and roll around Z (Y, X, Z order).
        float sinPitch = Math.Clamp(2 * (q.W * q.X - q.Y * q.Z), -1, 1);
        float pitch = MathF.Asin(sinPitch);
        float yaw = MathF.Atan2(2 * (q.W * q.Y + q.X * q.Z), 1 - 2 * (q.X * q.X + q.Y * q.Y));
        float roll = MathF.Atan2(2 * (q.W * q.Z + q.X * q.Y), 1 - 2 * (q.X * q.X + q.Z * q.Z));
        return new Vector3(pitch, yaw, roll) * (180 / MathF.PI);
    }

    // Columns sharing the row's width evenly.
    private static readonly string[] VectorAxes = ["X", "Y", "Z", "W"];
    private static readonly string[] AxisClasses = ["axis-x", "axis-y", "axis-z", "axis-w"];
    // One letter, like X/Y/Z, so the numbers keep their room in a narrow Inspector; the tooltip spells them out.
    private static readonly string[] RotationAxes = ["P", "Y", "R"];
    private const string RotationAxesTip = "Pitch: positive tips the nose down. Yaw: positive turns right. Roll: positive raises the right side.";

    // One number of a vector or rotation in its column, its axis named before it.
    private static void AddAxis(Grid row, int column, NumberField field, string axis, string? tip)
    {
        DockPanel cell = new();
        Label name = new(axis) { VerticalAlignment = VerticalAlignment.Center, ToolTip = tip ?? "" };
        name.Classes.Add("axis-label");
        // Its axis's colour, the transform handles' (pitch, yaw, roll turn about X, Y, Z).
        name.Classes.Add(AxisClasses[column]);
        DockPanel.SetDock(name, Dock.Left);
        cell.Add(name);
        cell.Add(field);
        Grid.SetColumn(cell, column);
        row.Add(cell);
    }

    private static Grid EvenRow(int count)
    {
        Grid row = new() { ColumnSpacing = 3 };
        for (int i = 0; i < count; ++i)
        {
            row.Columns.Add(GridLength.Star());
        }
        return row;
    }

    private NumberField Number(double step, double min, double max, Action<double> changed)
    {
        NumberField field = new()
        {
            Step = step,
            Minimum = min,
            Maximum = max,
            MinWidth = 36,
            VerticalAlignment = VerticalAlignment.Center,
        };
        bool showing = true;
        field.GotFocus += (_, _) => showing = false;
        field.LostFocus += (_, _) =>
        {
            showing = true;
            EndDrag();
        };
        field.ValueChanged += f =>
        {
            if (showing && !f.IsFocused)
            {
                return; // set from the value, not by the user
            }
            if ((f.State & UIState.Pressed) != 0)
            {
                BeginDrag(); // scrubbing
            }
            changed(f.Value);
        };
        field.PointerUp += (_, _) => EndDrag();
        return field;
    }

    private static JsonNode Number(double value, bool whole) =>
        whole ? JsonValue.Create((long)Math.Round(value)) : JsonValue.Create((float)value);

    private static (double Min, double Max) Limits(FieldKind kind) => kind switch
    {
        FieldKind.Byte => (byte.MinValue, byte.MaxValue),
        FieldKind.SByte => (sbyte.MinValue, sbyte.MaxValue),
        FieldKind.Int16 => (short.MinValue, short.MaxValue),
        FieldKind.UInt16 => (ushort.MinValue, ushort.MaxValue),
        FieldKind.Int32 => (int.MinValue, int.MaxValue),
        FieldKind.UInt32 => (uint.MinValue, uint.MaxValue),
        FieldKind.Int64 => (long.MinValue, long.MaxValue),
        FieldKind.UInt64 => (0, ulong.MaxValue),
        _ => (double.NegativeInfinity, double.PositiveInfinity),
    };

    private static float[] ReadFloats(JsonNode? value, int count)
    {
        float[] floats = new float[count];
        if (value is JsonArray array)
        {
            for (int i = 0; i < Math.Min(count, array.Count); ++i)
            {
                floats[i] = array[i] is JsonValue v && v.TryGetValue(out float f) ? f : 0;
            }
        }
        return floats;
    }

    private static JsonArray Floats(float[] values) => [.. values.Select(value => (JsonNode)JsonValue.Create(value))];

    /// <summary>A new item's or value's JSON: zeros, empties, the first enum name, identity for a rotation.</summary>
    internal static JsonNode? DefaultJson(SerializedField field, int depth = 0) => field.Kind switch
    {
        FieldKind.Boolean => JsonValue.Create(false),
        FieldKind.Single or FieldKind.Double => JsonValue.Create(0f),
        FieldKind.Byte or FieldKind.SByte or FieldKind.Int16 or FieldKind.UInt16 or FieldKind.Int32 or FieldKind.UInt32
            or FieldKind.Int64 or FieldKind.UInt64 => JsonValue.Create(0),
        FieldKind.String => JsonValue.Create(""),
        FieldKind.Guid => JsonValue.Create(Guid.Empty.ToString()),
        FieldKind.Enum => field.EnumNames.Count > 0 ? JsonValue.Create(field.EnumNames[0]) : null,
        FieldKind.Vector2 => Floats([0, 0]),
        FieldKind.Vector3 => Floats([0, 0, 0]),
        FieldKind.Vector4 => Floats([0, 0, 0, 0]),
        FieldKind.Quaternion => Floats([0, 0, 0, 1]),
        FieldKind.Matrix4x4 => Floats([1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1]),
        FieldKind.Array or FieldKind.List => new JsonArray(),
        FieldKind.FixedArray when depth < 8 => new JsonArray(
            [.. Enumerable.Range(0, field.FixedLength).Select(_ => DefaultJson(field.Element!, depth + 1))]),
        FieldKind.Dictionary => new JsonObject(),
        FieldKind.Serialized when CurveField.Holds(field) => new JsonArray(),
        FieldKind.Serialized when depth < 8 => new JsonObject(
            field.Fields.Select(inner => KeyValuePair.Create(inner.Name, DefaultJson(inner, depth + 1)))),
        _ => null, // AssetId, Entity, Nullable, and types nested too deep
    };

    // A matrix row: four numbers at an offset of the matrix's sixteen.
    private sealed class MatrixRow : UIElement
    {
        private readonly Grid _numbers;

        public MatrixRow(FieldEditor owner, int row)
        {
            Grid numbers = EvenRow(4);
            _numbers = numbers;
            numbers.Margin = new Thickness(owner.NameWidth, 0, 0, 0);
            NumberField[] fields = new NumberField[4];
            for (int i = 0; i < 4; ++i)
            {
                int index = row * 4 + i;
                fields[i] = owner.Number(0.01, double.NegativeInfinity, double.PositiveInfinity, value =>
                {
                    float[] floats = ReadFloats(owner._value, 16);
                    floats[index] = (float)value;
                    owner.Commit(Floats(floats));
                });
                Grid.SetColumn(fields[i], i);
                numbers.Add(fields[i]);
            }
            AddChild(numbers);
            Action<JsonNode?>? before = owner._show;
            owner._show = value =>
            {
                before?.Invoke(value);
                float[] floats = ReadFloats(value, 16);
                for (int i = 0; i < 4; ++i)
                {
                    if (!fields[i].IsFocused)
                    {
                        fields[i].Value = Math.Round(floats[row * 4 + i], 4);
                    }
                }
            };
        }

        // Under the values, past the name column.
        public void Indent(float nameWidth) => _numbers.Margin = new Thickness(nameWidth, 0, 0, 0);
    }
}

// The edge of a field's name column (ADR 0130): dragging it sets the
// Inspector's name width, every row following.
internal sealed class NameGrip : UIElement
{
    private readonly FieldEditor _field;
    private float _startX, _startWidth;

    public NameGrip(FieldEditor field)
    {
        _field = field;
        Width = 5;
        Classes.Add("name-grip");
        ToolTip = "Drag to widen or narrow the names";
    }

    protected override void OnPointerDown(PointerEvent e)
    {
        if (e.Button == PointerButton.Left)
        {
            e.Handled = true;
            _startX = e.Position.X;
            _startWidth = _field.NameWidth;
        }
    }

    protected override void OnPointerMove(PointerEvent e)
    {
        if ((State & UIState.Pressed) != 0)
        {
            e.Handled = true;
            _field.DragName(_startWidth + e.Position.X - _startX);
        }
    }
}

/// <summary>A small button showing a Lucide icon (ADR 0124): a fold's chevron, a menu's dots, an arrow, a cross.</summary>
public sealed class IconButton : ButtonBase
{
    private readonly Icon _icon;

    public IconButton(string shows, string toolTip = "")
    {
        _shows = shows ?? "";
        _icon = EditorIcons.Icon(_shows);
        _icon.Classes.Add("small");
        Content = _icon;
        ToolTip = toolTip;
        Width = 20;
        Height = 20;
        VerticalAlignment = VerticalAlignment.Center;
    }

    /// <summary>Its icon's Lucide name (ADR 0124): "chevron-down", "ellipsis-vertical", "x".</summary>
    public string Shows
    {
        get => _shows;
        set
        {
            _shows = value ?? "";
            _icon.Glyph = EditorIcons.Glyph(_shows);
        }
    }

    private string _shows = "";
}
