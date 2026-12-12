using System.Diagnostics;
using VB7.Compiler;

namespace VB7.Designer;

// ---------------------------------------------------------------------
// Designer main window (phase 3B shell): Delphi-style grouped
// component palette (left), design canvas (center), Object Inspector
// with searchable Properties + Events tabs (right), flat toolbar with
// open/save/compile/run/zoom, output pane for vb7c. All state lives
// in DesignerSession; this form is view + gestures only.
// ---------------------------------------------------------------------

internal sealed class MainForm : Form
{
    private DesignerSession _session;
    private readonly DesignCanvas _canvas;
    private readonly ComboBox _objectSelector = new();
    private readonly TextBox _propertySearch = new();
    private readonly DataGridView _propertyGrid = new();
    private readonly DataGridView _eventGrid = new();
    private readonly TextBox _output = new();
    private readonly Panel _outputPanel = new();
    private readonly ToolStripStatusLabel _status = new();
    private readonly ToolStripStatusLabel _selectionStatus = new();
    private string _objectListKey = "";
    private bool _refreshingInspector;

    public MainForm(DesignerSession session)
    {
        _session = session;
        _canvas = new DesignCanvas(session);
        _canvas.HandlerRequested += OnHandlerRequested;

        Text = "VB7 Designer";
        Font = Theme.Ui;
        BackColor = Theme.Background;
        Size = new Size(1280, 800);
        MinimumSize = new Size(900, 560);
        KeyPreview = true;
        AutoScaleMode = AutoScaleMode.Dpi;

        Controls.Add(BuildLayout());
        Controls.Add(BuildMenuStrip());
        _session.Changed += RefreshAll;
        FormClosing += OnFormClosing;
        RefreshAll();
    }

    // ---- layout -----------------------------------------------------------

    private Control BuildLayout()
    {
        var root = new Panel { Dock = DockStyle.Fill };

        var toolbar = BuildToolbar();
        toolbar.Dock = DockStyle.Top;

        var statusStrip = new StatusStrip
        {
            BackColor = Theme.Surface,
            Font = Theme.UiSmall,
        };
        _status.Spring = true;
        _status.TextAlign = ContentAlignment.MiddleLeft;
        statusStrip.Items.Add(_status);
        statusStrip.Items.Add(_selectionStatus);

        var palette = BuildPalette();
        palette.Dock = DockStyle.Left;
        var paletteSplitter = new Splitter
        {
            Dock = DockStyle.Left, Width = 4, BackColor = Theme.Border,
        };

        var inspector = BuildInspector();
        inspector.Dock = DockStyle.Right;
        var inspectorSplitter = new Splitter
        {
            Dock = DockStyle.Right, Width = 4, BackColor = Theme.Border,
        };

        _outputPanel.Dock = DockStyle.Bottom;
        _outputPanel.Height = 130;
        _outputPanel.Visible = false;
        _outputPanel.BackColor = Theme.Surface;
        var outputTitle = new Label
        {
            Text = "Output (vb7c)",
            Font = Theme.UiBold,
            ForeColor = Theme.Muted,
            Dock = DockStyle.Top,
            Height = 20,
            Padding = new Padding(8, 3, 0, 0),
        };
        _output.Multiline = true;
        _output.ReadOnly = true;
        _output.ScrollBars = ScrollBars.Vertical;
        _output.Font = Theme.Mono;
        _output.BorderStyle = BorderStyle.None;
        _output.Dock = DockStyle.Fill;
        _outputPanel.Controls.Add(_output);
        _outputPanel.Controls.Add(outputTitle);

        _canvas.Dock = DockStyle.Fill;

        // Dock order: fill first, then edges.
        root.Controls.Add(_canvas);
        root.Controls.Add(_outputPanel);
        root.Controls.Add(inspectorSplitter);
        root.Controls.Add(inspector);
        root.Controls.Add(paletteSplitter);
        root.Controls.Add(palette);
        root.Controls.Add(statusStrip);
        root.Controls.Add(toolbar);
        return root;
    }

    private ToolStrip BuildToolbar()
    {
        var strip = new ToolStrip
        {
            BackColor = Theme.Surface,
            GripStyle = ToolStripGripStyle.Hidden,
            Font = Theme.Ui,
            Padding = new Padding(6, 3, 6, 3),
        };
        ToolStripButton Button(string text, EventHandler onClick, string tip)
        {
            var button = new ToolStripButton(text)
            {
                ToolTipText = tip,
                DisplayStyle = ToolStripItemDisplayStyle.Text,
            };
            button.Click += onClick;
            strip.Items.Add(button);
            return button;
        }
        void Separator() => strip.Items.Add(new ToolStripSeparator());

        Button("New", (_, _) => NewForm(), "New form (Ctrl+N)");
        Button("Open", (_, _) => OpenForm(), "Open .frm (Ctrl+O)");
        Button("Save", (_, _) => SaveForm(), "Save (Ctrl+S)");
        Separator();
        Button("Undo", (_, _) => _session.Undo(), "Undo (Ctrl+Z)");
        Button("Redo", (_, _) => _session.Redo(), "Redo (Ctrl+Y)");
        Separator();
        Button("Duplicate", (_, _) => _session.DuplicateSelection(),
            "Duplicate selection (Ctrl+D)");
        Button("Delete", (_, _) => _session.DeleteSelection(),
            "Delete selection (Del)");
        Button("Bring to Front", (_, _) =>
        {
            if (_session.PrimarySelection is { } c) _session.BringToFront(c);
        }, "Bring to front");
        Button("Send to Back", (_, _) =>
        {
            if (_session.PrimarySelection is { } c) _session.SendToBack(c);
        }, "Send to back");
        Separator();
        var compile = Button("Compile", async (_, _) => await CompileAsync(run: false),
            "Compile with vb7c (Ctrl+Shift+B)");
        compile.ForeColor = Theme.Accent;
        compile.Font = Theme.UiBold;
        var run = Button("▶ Run", async (_, _) => await CompileAsync(run: true),
            "Compile and run (F5)");
        run.ForeColor = Theme.Accent;
        run.Font = Theme.UiBold;
        Separator();

        var snap = new ToolStripButton("Snap")
        {
            CheckOnClick = true,
            Checked = true,
            ToolTipText = "Snap to grid (120 twips)",
        };
        snap.CheckedChanged += (_, _) =>
        {
            _session.SnapEnabled = snap.Checked;
            _canvas.Rebuild();
        };
        strip.Items.Add(snap);

        strip.Items.Add(new ToolStripLabel("Zoom"));
        var zoom = new ToolStripComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 70,
        };
        zoom.Items.AddRange(new object[]
            { "50%", "75%", "100%", "125%", "150%", "200%" });
        zoom.SelectedIndex = 2;
        zoom.SelectedIndexChanged += (_, _) =>
            _canvas.Zoom = zoom.SelectedIndex switch
            {
                0 => 0.5, 1 => 0.75, 3 => 1.25, 4 => 1.5, 5 => 2.0,
                _ => 1.0,
            };
        strip.Items.Add(zoom);
        return strip;
    }

    private MenuStrip BuildMenuStrip()
    {
        var menu = new MenuStrip
        {
            BackColor = Theme.Surface,
            Font = Theme.Ui,
        };
        ToolStripMenuItem Item(string text, EventHandler onClick)
        {
            var item = new ToolStripMenuItem(text);
            item.Click += onClick;
            return item;
        }
        var file = new ToolStripMenuItem("File");
        file.DropDownItems.AddRange(new ToolStripItem[]
        {
            Item("New", (_, _) => NewForm()),
            Item("Open…", (_, _) => OpenForm()),
            Item("Save", (_, _) => SaveForm()),
            Item("Save As…", (_, _) => SaveFormAs()),
            new ToolStripSeparator(),
            Item("Exit", (_, _) => Close()),
        });
        var edit = new ToolStripMenuItem("Edit");
        edit.DropDownItems.AddRange(new ToolStripItem[]
        {
            Item("Undo", (_, _) => _session.Undo()),
            Item("Redo", (_, _) => _session.Redo()),
            new ToolStripSeparator(),
            Item("Duplicate", (_, _) => _session.DuplicateSelection()),
            Item("Delete", (_, _) => _session.DeleteSelection()),
            Item("Select All", (_, _) => _session.SelectAll()),
            new ToolStripSeparator(),
            Item("Bring to Front", (_, _) =>
            {
                if (_session.PrimarySelection is { } c) _session.BringToFront(c);
            }),
            Item("Send to Back", (_, _) =>
            {
                if (_session.PrimarySelection is { } c) _session.SendToBack(c);
            }),
        });
        var align = new ToolStripMenuItem("Align");
        foreach (var (text, mode) in new[]
        {
            ("Lefts", DesignerSession.Alignment.Left),
            ("Rights", DesignerSession.Alignment.Right),
            ("Tops", DesignerSession.Alignment.Top),
            ("Bottoms", DesignerSession.Alignment.Bottom),
            ("Centers (horizontal)", DesignerSession.Alignment.CenterHorizontal),
            ("Centers (vertical)", DesignerSession.Alignment.CenterVertical),
        })
        {
            var captured = mode;
            align.DropDownItems.Add(Item(text,
                (_, _) => _session.AlignSelection(captured)));
        }
        var build = new ToolStripMenuItem("Build");
        build.DropDownItems.AddRange(new ToolStripItem[]
        {
            Item("Compile", async (_, _) => await CompileAsync(run: false)),
            Item("Compile and Run", async (_, _) => await CompileAsync(run: true)),
            new ToolStripSeparator(),
            Item("View Code", (_, _) => ShowCodeDialog(null)),
        });
        menu.Items.AddRange(new ToolStripItem[] { file, edit, align, build });
        MainMenuStrip = menu;
        return menu;
    }

    // ---- palette -------------------------------------------------------------

    private Control BuildPalette()
    {
        var panel = new Panel
        {
            Width = 188,
            BackColor = Theme.Surface,
            AutoScroll = true,
            Padding = new Padding(8),
        };
        var y = 8;
        foreach (var group in ControlCatalog.Palette
                     .GroupBy(p => p.Group))
        {
            var header = new Label
            {
                Text = group.Key.ToUpperInvariant(),
                Font = new Font("Segoe UI", 8f, FontStyle.Bold),
                ForeColor = Theme.Muted,
                Location = new Point(10, y),
                AutoSize = true,
            };
            panel.Controls.Add(header);
            y += 22;
            foreach (var item in group)
            {
                var button = new Button
                {
                    Text = "  " + item.DisplayName,
                    TextAlign = ContentAlignment.MiddleLeft,
                    FlatStyle = FlatStyle.Flat,
                    Font = Theme.Ui,
                    ForeColor = Theme.Text,
                    BackColor = Theme.Surface,
                    Location = new Point(8, y),
                    Size = new Size(164, 28),
                    Tag = item,
                    Cursor = Cursors.Hand,
                };
                button.FlatAppearance.BorderSize = 0;
                button.FlatAppearance.MouseOverBackColor = Theme.AccentSoft;
                var dragStart = Point.Empty;
                var dragged = false;
                button.MouseDown += (_, e) =>
                {
                    dragStart = e.Location;
                    dragged = false;
                };
                button.MouseMove += (_, e) =>
                {
                    if (e.Button != MouseButtons.Left || dragged) return;
                    if (Math.Abs(e.X - dragStart.X) +
                        Math.Abs(e.Y - dragStart.Y) < 6) return;
                    dragged = true;
                    button.DoDragDrop(item, DragDropEffects.Copy);
                };
                button.Click += (_, _) =>
                {
                    if (dragged) { dragged = false; return; }
                    _session.AddControl(item);
                };
                panel.Controls.Add(button);
                y += 30;
            }
            y += 10;
        }
        var hint = new Label
        {
            Text = "Click to add, or drag\nonto the form.",
            Font = Theme.UiSmall,
            ForeColor = Theme.Muted,
            Location = new Point(10, y),
            AutoSize = true,
        };
        panel.Controls.Add(hint);
        return panel;
    }

    // ---- Object Inspector ------------------------------------------------------

    private Control BuildInspector()
    {
        var panel = new Panel
        {
            Width = 300,
            BackColor = Theme.Surface,
            Padding = new Padding(8),
        };
        var title = new Label
        {
            Text = "Object Inspector",
            Font = Theme.UiBold,
            ForeColor = Theme.Text,
            Dock = DockStyle.Top,
            Height = 22,
        };
        _objectSelector.DropDownStyle = ComboBoxStyle.DropDownList;
        _objectSelector.Font = Theme.Ui;
        _objectSelector.Dock = DockStyle.Top;
        _objectSelector.SelectedIndexChanged += (_, _) =>
        {
            if (_refreshingInspector) return;
            if (_objectSelector.SelectedItem is ControlChoice choice)
                _session.Select(choice.Control);
        };
        _propertySearch.PlaceholderText = "Search properties…";
        _propertySearch.Font = Theme.Ui;
        _propertySearch.Dock = DockStyle.Top;
        _propertySearch.TextChanged += (_, _) => RefreshPropertyGrid();

        var tabs = new TabControl
        {
            Dock = DockStyle.Fill,
            Font = Theme.Ui,
        };
        var propertiesTab = new TabPage("Properties");
        var eventsTab = new TabPage("Events");
        StyleGrid(_propertyGrid);
        StyleGrid(_eventGrid);
        _propertyGrid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "Name", HeaderText = "Property", Width = 118,
            ReadOnly = true,
        });
        _propertyGrid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "Value", HeaderText = "Value",
            AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
        });
        _propertyGrid.CellEndEdit += OnPropertyEdited;
        _propertyGrid.CellDoubleClick += OnPropertyDoubleClick;
        propertiesTab.Controls.Add(_propertyGrid);

        _eventGrid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "Event", HeaderText = "Event", Width = 104,
            ReadOnly = true,
        });
        _eventGrid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "Handler", HeaderText = "Handler",
            AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
            ReadOnly = true,
        });
        _eventGrid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "Exists", HeaderText = "", Width = 28, ReadOnly = true,
        });
        _eventGrid.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex < 0) return;
            if (_eventGrid.Rows[e.RowIndex].Tag is EventRow row &&
                _session.PrimarySelection is { } control)
                OnHandlerRequested(control, row.Descriptor.Name);
        };
        eventsTab.Controls.Add(_eventGrid);
        tabs.TabPages.Add(propertiesTab);
        tabs.TabPages.Add(eventsTab);

        panel.Controls.Add(tabs);
        panel.Controls.Add(_propertySearch);
        panel.Controls.Add(_objectSelector);
        panel.Controls.Add(title);
        return panel;
    }

    private static void StyleGrid(DataGridView grid)
    {
        grid.Dock = DockStyle.Fill;
        grid.Font = Theme.Ui;
        grid.BackgroundColor = Theme.Surface;
        grid.BorderStyle = BorderStyle.None;
        grid.RowHeadersVisible = false;
        grid.AllowUserToAddRows = false;
        grid.AllowUserToDeleteRows = false;
        grid.AllowUserToResizeRows = false;
        grid.SelectionMode = DataGridViewSelectionMode.CellSelect;
        grid.ColumnHeadersDefaultCellStyle.BackColor = Theme.Background;
        grid.ColumnHeadersDefaultCellStyle.Font = Theme.UiBold;
        grid.EnableHeadersVisualStyles = false;
        grid.RowTemplate.Height = 22;
    }

    private sealed record ControlChoice(FrmControl Control)
    {
        public override string ToString() =>
            $"{Control.Name}  ({Control.ShortType})";
    }

    private void RefreshAll()
    {
        var file = _session.FilePath is null
            ? _session.Document.Name + ".frm (new)"
            : Path.GetFileName(_session.FilePath);
        Text = $"VB7 Designer — {file}{(_session.IsDirty ? " *" : "")}";
        _status.Text = _session.FilePath ?? "Unsaved form";
        var primary = _session.PrimarySelection;
        _selectionStatus.Text = primary is null ? "" :
            $"{primary.Name} ({primary.ShortType})  " +
            BoundsText(primary) +
            (_session.Selection.Count > 1
                ? $"  ·  {_session.Selection.Count} selected" : "");
        RefreshObjectSelector();
        if (!_propertyGrid.IsCurrentCellInEditMode)
            RefreshPropertyGrid();
        RefreshEventGrid();
    }

    private string BoundsText(FrmControl control)
    {
        var b = _session.GetBounds(control);
        return control.IsForm
            ? $"{b.Width}×{b.Height} twips"
            : $"L{b.Left} T{b.Top} {b.Width}×{b.Height} twips";
    }

    private void RefreshObjectSelector()
    {
        var controls = new[] { _session.Document.Root }
            .Concat(_session.Document.AllControls()).ToList();
        var key = string.Join("|", controls.Select(c => c.Name));
        _refreshingInspector = true;
        try
        {
            if (key != _objectListKey)
            {
                _objectListKey = key;
                _objectSelector.Items.Clear();
                foreach (var control in controls)
                    _objectSelector.Items.Add(new ControlChoice(control));
            }
            var primary = _session.PrimarySelection;
            for (var i = 0; i < _objectSelector.Items.Count; i++)
                if (_objectSelector.Items[i] is ControlChoice choice &&
                    choice.Control == primary)
                    _objectSelector.SelectedIndex = i;
        }
        finally
        {
            _refreshingInspector = false;
        }
    }

    private void RefreshPropertyGrid()
    {
        var control = _session.PrimarySelection;
        _propertyGrid.Rows.Clear();
        if (control is null) return;
        var filter = _propertySearch.Text.Trim();
        bool Matches(string name) => filter.Length == 0 ||
            name.Contains(filter, StringComparison.OrdinalIgnoreCase);

        if (Matches("Name"))
        {
            var row = _propertyGrid.Rows[_propertyGrid.Rows.Add(
                "Name", control.Name)];
            row.Tag = "Name";
            row.Cells[0].Style.Font = Theme.UiBold;
        }
        foreach (var property in _session.GetPropertyRows(control))
        {
            if (!Matches(property.Descriptor.Name)) continue;
            var index = _propertyGrid.Rows.Add();
            var row = _propertyGrid.Rows[index];
            row.Tag = property.Descriptor.Name;
            row.Cells[0].Value = property.Descriptor.Name;
            if (!property.IsSet)
                row.Cells[0].Style.ForeColor = Theme.Muted;
            row.Cells[1] = ValueCell(property);
        }
    }

    private static DataGridViewCell ValueCell(PropertyRow property)
    {
        var descriptor = property.Descriptor;
        if (descriptor.Kind is PropertyKind.Boolean or PropertyKind.Enum)
        {
            var cell = new DataGridViewComboBoxCell
            {
                FlatStyle = FlatStyle.Flat,
            };
            cell.Items.Add("");
            if (descriptor.Kind == PropertyKind.Boolean)
            {
                cell.Items.Add("True");
                cell.Items.Add("False");
            }
            else if (descriptor.Choices is not null)
            {
                for (var i = 0; i < descriptor.Choices.Length; i++)
                    cell.Items.Add(descriptor.ChoiceText(i));
            }
            if (!cell.Items.Contains(property.Text))
                cell.Items.Add(property.Text);
            cell.Value = property.Text;
            return cell;
        }
        return new DataGridViewTextBoxCell { Value = property.Text };
    }

    private void OnPropertyEdited(object? sender, DataGridViewCellEventArgs e)
    {
        if (e.RowIndex < 0 || e.ColumnIndex != 1) return;
        var control = _session.PrimarySelection;
        if (control is null) return;
        var row = _propertyGrid.Rows[e.RowIndex];
        if (row.Tag is not string name) return;
        var text = row.Cells[1].Value?.ToString() ?? "";
        try
        {
            _session.SetPropertyFromText(control, name, text);
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException)
        {
            MessageBox.Show(this, ex.Message, "VB7 Designer",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            RefreshPropertyGrid();
        }
    }

    private void OnPropertyDoubleClick(object? sender,
        DataGridViewCellEventArgs e)
    {
        if (e.RowIndex < 0) return;
        var control = _session.PrimarySelection;
        if (control is null) return;
        var row = _propertyGrid.Rows[e.RowIndex];
        if (row.Tag is not string name) return;
        var descriptor = ControlCatalog.FindProperty(control.ShortType, name);
        if (descriptor?.Kind != PropertyKind.Color) return;
        using var dialog = new ColorDialog { FullOpen = true };
        if (control.GetInt(name) is { } ole)
            dialog.Color = VB7.WinForms.VbConvert.FromOle(ole);
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            var color = dialog.Color;
            _session.SetPropertyFromText(control, name,
                $"#{color.R:X2}{color.G:X2}{color.B:X2}");
        }
    }

    private void RefreshEventGrid()
    {
        var control = _session.PrimarySelection;
        _eventGrid.Rows.Clear();
        if (control is null) return;
        foreach (var row in _session.GetEventRows(control))
        {
            var index = _eventGrid.Rows.Add(
                row.Descriptor.Name + (row.Descriptor.IsDefault ? " ★" : ""),
                row.HandlerName,
                row.Exists ? "●" : "");
            _eventGrid.Rows[index].Tag = row;
            if (row.Exists)
                _eventGrid.Rows[index].Cells[2].Style.ForeColor = Theme.Accent;
        }
    }

    // ---- handler stubs / code viewer -------------------------------------------

    private void OnHandlerRequested(FrmControl control, string eventName)
    {
        var existed = _session.HandlerExists(control, eventName);
        var handler = _session.EnsureHandler(control, eventName);
        _status.Text = existed
            ? $"Handler {handler} already exists."
            : $"Created handler stub {handler}.";
        ShowCodeDialog(handler);
    }

    /// <summary>Minimal code viewer/editor for the code section.
    /// The full code editor is phase 4 (integrated IDE).</summary>
    private void ShowCodeDialog(string? highlightHandler)
    {
        using var dialog = new Form
        {
            Text = $"Code — {_session.Document.Name}",
            Font = Theme.Ui,
            Size = new Size(720, 520),
            StartPosition = FormStartPosition.CenterParent,
            BackColor = Theme.Surface,
        };
        var editor = new RichTextBox
        {
            Dock = DockStyle.Fill,
            Font = Theme.Mono,
            BorderStyle = BorderStyle.None,
            Text = _session.Document.Code.Replace("\n", "\r\n"),
            AcceptsTab = true,
        };
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 42,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(8),
            BackColor = Theme.Background,
        };
        var apply = new Button { Text = "Apply", Width = 90 };
        var close = new Button { Text = "Close", Width = 90 };
        apply.Click += (_, _) =>
        {
            _session.ReplaceCode(editor.Text.Replace("\r\n", "\n"));
            dialog.Close();
        };
        close.Click += (_, _) => dialog.Close();
        buttons.Controls.Add(apply);
        buttons.Controls.Add(close);
        dialog.Controls.Add(editor);
        dialog.Controls.Add(buttons);
        if (highlightHandler is not null)
        {
            var index = editor.Text.IndexOf(highlightHandler,
                StringComparison.OrdinalIgnoreCase);
            if (index >= 0)
            {
                editor.Select(index, highlightHandler.Length);
                editor.ScrollToCaret();
            }
        }
        dialog.ShowDialog(this);
    }

    // ---- file operations ---------------------------------------------------------

    private bool ConfirmDiscardIfDirty()
    {
        if (!_session.IsDirty) return true;
        var answer = MessageBox.Show(this,
            "The form has unsaved changes. Save them first?",
            "VB7 Designer", MessageBoxButtons.YesNoCancel,
            MessageBoxIcon.Question);
        return answer switch
        {
            DialogResult.Yes => SaveForm(),
            DialogResult.No => true,
            _ => false,
        };
    }

    private void SetSession(DesignerSession session)
    {
        _session.Changed -= RefreshAll;
        _session = session;
        _session.Changed += RefreshAll;
        _objectListKey = "";
        _canvas.SetSession(session);
        RefreshAll();
    }

    private void NewForm()
    {
        if (!ConfirmDiscardIfDirty()) return;
        SetSession(DesignerSession.NewForm());
    }

    private void OpenForm()
    {
        if (!ConfirmDiscardIfDirty()) return;
        using var dialog = new OpenFileDialog
        {
            Filter = "VB6 form (*.frm)|*.frm|All files (*.*)|*.*",
            Title = "Open form",
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            SetSession(DesignerSession.Open(dialog.FileName));
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "VB7 Designer",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private bool SaveForm()
    {
        if (_session.FilePath is null) return SaveFormAs();
        _session.Save();
        _status.Text = $"Saved {_session.FilePath}";
        return true;
    }

    private bool SaveFormAs()
    {
        using var dialog = new SaveFileDialog
        {
            Filter = "VB6 form (*.frm)|*.frm|All files (*.*)|*.*",
            FileName = _session.Document.Name + ".frm",
            Title = "Save form",
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return false;
        _session.Save(dialog.FileName);
        _status.Text = $"Saved {_session.FilePath}";
        return true;
    }

    private void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (!ConfirmDiscardIfDirty()) e.Cancel = true;
    }

    // ---- compile / run --------------------------------------------------------------

    private async Task CompileAsync(bool run)
    {
        if (_session.IsDirty || _session.FilePath is null)
        {
            if (!SaveForm()) return;
        }
        var vb7c = DesignerSession.ResolveVb7c();
        if (vb7c is null)
        {
            using var dialog = new OpenFileDialog
            {
                Filter = "vb7c (vb7c.dll;vb7c.exe)|vb7c.dll;vb7c.exe",
                Title = "Locate vb7c",
            };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            vb7c = dialog.FileName;
            Environment.SetEnvironmentVariable("VB7C", vb7c);
        }
        var command = _session.BuildCompileCommand(vb7c);
        _outputPanel.Visible = true;
        _output.Text = $"> {command.DisplayText}\r\n";
        _status.Text = "Compiling…";
        try
        {
            var (exitCode, output) = await _session.RunCompileAsync(command);
            _output.AppendText(output.Replace("\n", "\r\n"));
            _output.SelectionStart = _output.TextLength;
            _output.ScrollToCaret();
            if (exitCode != 0)
            {
                _status.Text = $"Compile failed (exit {exitCode}).";
                return;
            }
            _status.Text = $"Compiled {command.ExpectedExePath}";
            if (run && command.ExpectedExePath is not null &&
                File.Exists(command.ExpectedExePath))
            {
                Process.Start(new ProcessStartInfo(command.ExpectedExePath)
                {
                    UseShellExecute = true,
                    WorkingDirectory = command.OutputDirectory,
                });
                _status.Text = $"Running {Path.GetFileName(command.ExpectedExePath)}";
            }
        }
        catch (Exception ex)
        {
            _output.AppendText(ex.Message + "\r\n");
            _status.Text = "Compile error: " + ex.Message;
        }
    }

    // ---- keyboard ----------------------------------------------------------------------

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        var editingText = ActiveControl is TextBoxBase or ComboBox ||
            _propertyGrid.IsCurrentCellInEditMode;
        switch (keyData)
        {
            case Keys.Control | Keys.N: NewForm(); return true;
            case Keys.Control | Keys.O: OpenForm(); return true;
            case Keys.Control | Keys.S: SaveForm(); return true;
            case Keys.Control | Keys.Shift | Keys.S: SaveFormAs(); return true;
            case Keys.Control | Keys.Z: _session.Undo(); return true;
            case Keys.Control | Keys.Y: _session.Redo(); return true;
            case Keys.F5: _ = CompileAsync(run: true); return true;
            case Keys.Control | Keys.Shift | Keys.B:
                _ = CompileAsync(run: false); return true;
        }
        if (!editingText)
        {
            switch (keyData)
            {
                case Keys.Delete: _session.DeleteSelection(); return true;
                case Keys.Control | Keys.D:
                    _session.DuplicateSelection(); return true;
                case Keys.Control | Keys.A: _session.SelectAll(); return true;
                case Keys.Left: Nudge(-1, 0); return true;
                case Keys.Right: Nudge(1, 0); return true;
                case Keys.Up: Nudge(0, -1); return true;
                case Keys.Down: Nudge(0, 1); return true;
            }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void Nudge(int dx, int dy)
    {
        var step = _session.SnapEnabled ? _session.GridTwips : 15;
        _session.MoveSelection(dx * step, dy * step);
    }
}
