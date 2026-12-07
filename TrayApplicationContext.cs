using System.ComponentModel;
using System.Drawing;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace ShortCutTool;

/// <summary>
/// Manages the system tray application context, including the tray icon and context menu.
/// Provides UI for viewing and managing shortcuts.
/// </summary>
public class TrayApplicationContext : ApplicationContext
{
    private readonly NotifyIcon _trayIcon;
    private readonly AppShortcutConfig _config;
    private readonly List<ShortcutMapping> _shortcuts;
    private readonly HoldTrigger _activeHoldTrigger; // what the hook was started with; edits apply after restart

    /// <summary>
    /// Initializes a new instance of the TrayApplicationContext class.
    /// </summary>
    /// <param name="config">The configuration to display and edit (saved by Save &amp; Restart)</param>
    /// <param name="openManagerOnStart">Open the Shortcut Manager once the message loop starts (first run / nothing configured)</param>
    public TrayApplicationContext(AppShortcutConfig config, bool openManagerOnStart = false)
    {
        _config = config;
        _shortcuts = config.Shortcuts;
        _activeHoldTrigger = config.HoldTrigger;

        _trayIcon = new NotifyIcon
        {
            Icon = LoadApplicationIcon(),
            ContextMenuStrip = CreateContextMenu(),
            Visible = true,
            Text = $"ShortCut Tool - {_shortcuts.Count} shortcuts active"
        };

        _trayIcon.DoubleClick += OnTrayIconDoubleClick;

        // Exit cleanly on sign-out, and when an installer asks running apps to close
        // (Restart Manager sends the same session-end messages).
        SystemEvents.SessionEnded += OnSessionEnded;

        if (openManagerOnStart)
        {
            // Defer until Application.Run has started the message loop.
            var timer = new System.Windows.Forms.Timer { Interval = 1 };
            timer.Tick += (s, e) =>
            {
                timer.Stop();
                timer.Dispose();
                ShowShortcutInformation();
            };
            timer.Start();
        }
    }

    private Icon LoadApplicationIcon()
    {
        // Try to load the custom icon from the application
        try
        {
            // The icon is embedded in the .exe by the build process
            var iconPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ShortCutTool.exe");
            if (File.Exists(iconPath))
            {
                var icon = Icon.ExtractAssociatedIcon(iconPath);
                if (icon != null)
                    return icon;
            }
        }
        catch
        {
            // Fall through to default icon
        }

        // Fallback: try to load from the icon file directly (for development/debugging)
        try
        {
            var iconFilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets", "Icons", "app.ico");
            if (File.Exists(iconFilePath))
            {
                return new Icon(iconFilePath, 16, 16); // Use 16x16 for tray
            }
        }
        catch
        {
            // Fall through to system icon
        }

        // Final fallback: use system application icon
        return SystemIcons.Application;
    }

    private ContextMenuStrip CreateContextMenu()
    {
        var menu = new ContextMenuStrip();

        var statusItem = new ToolStripMenuItem($"{_shortcuts.Count} shortcuts active")
        {
            Enabled = false
        };
        menu.Items.Add(statusItem);

        menu.Items.Add(new ToolStripSeparator());

        var showShortcutsItem = new ToolStripMenuItem("Show Shortcuts...", null, OnShowShortcuts);
        menu.Items.Add(showShortcutsItem);

        var startWithWindowsItem = new ToolStripMenuItem("Start with Windows", null, OnToggleStartWithWindows)
        {
            Checked = StartupRegistration.IsEnabled
        };
        menu.Items.Add(startWithWindowsItem);

        var openConfigFolderItem = new ToolStripMenuItem("Open Config Folder", null, (s, e) => OpenFolder(AppPaths.ConfigDirectory));
        menu.Items.Add(openConfigFolderItem);

        var openLogFolderItem = new ToolStripMenuItem("Open Log Folder", null, (s, e) => OpenFolder(AppPaths.LogDirectory));
        menu.Items.Add(openLogFolderItem);

        var aboutItem = new ToolStripMenuItem("About...", null, OnAbout);
        menu.Items.Add(aboutItem);

        menu.Items.Add(new ToolStripSeparator());

        var exitItem = new ToolStripMenuItem("Exit", null, OnExit);
        menu.Items.Add(exitItem);

        return menu;
    }

    private void OnTrayIconDoubleClick(object? sender, EventArgs e)
    {
        ShowShortcutInformation();
    }

    private void OnShowShortcuts(object? sender, EventArgs e)
    {
        ShowShortcutInformation();
    }

    private void OnToggleStartWithWindows(object? sender, EventArgs e)
    {
        if (sender is not ToolStripMenuItem item) return;

        try
        {
            if (item.Checked)
            {
                StartupRegistration.Disable();
            }
            else
            {
                StartupRegistration.Enable();
            }
            item.Checked = StartupRegistration.IsEnabled;
            Log.Info($"Start with Windows set to {item.Checked}");
        }
        catch (Exception ex)
        {
            Log.Error("Could not change the Start with Windows setting", ex);
            MessageBox.Show($"Could not change the startup setting: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static void OpenFolder(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = folder,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Log.Error($"Could not open folder {folder}", ex);
            MessageBox.Show($"Could not open {folder}: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OnAbout(object? sender, EventArgs e)
    {
        var assembly = System.Reflection.Assembly.GetExecutingAssembly();

        // "1.2.0+<commit>" -> "1.2.0"; keeps pre-release suffixes such as "1.3.0-beta.1"
        var version = assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
            .FirstOrDefault()?.InformationalVersion.Split('+')[0]
            ?? assembly.GetName().Version?.ToString(3)
            ?? "unknown";

        var copyright = assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyCopyrightAttribute), false)
            .OfType<System.Reflection.AssemblyCopyrightAttribute>()
            .FirstOrDefault()?.Copyright;

        MessageBox.Show(
            BuildAboutText(version, copyright, _activeHoldTrigger, _shortcuts.Count, AppPaths.ConfigFile),
            "About ShortCut Tool",
            MessageBoxButtons.OK,
            MessageBoxIcon.Information);
    }

    /// <summary>
    /// Text for the About box. Describes the hold trigger the running hook is using, which may
    /// differ from an unsaved choice in the Shortcut Manager.
    /// </summary>
    internal static string BuildAboutText(string version, string? copyright, HoldTrigger activeHoldTrigger, int shortcutCount, string configFile)
    {
        var held = activeHoldTrigger switch
        {
            HoldTrigger.Escape => "Escape",
            HoldTrigger.CapsLock => "Caps Lock",
            _ => null
        };

        var text = new StringBuilder();
        text.AppendLine("ShortCut Tool");
        text.AppendLine($"Version {version}");
        text.AppendLine();
        text.AppendLine("Launch applications and cycle through their windows");
        text.AppendLine("with keyboard shortcuts.");
        text.AppendLine();
        text.AppendLine("Forward:  Meh (Ctrl+Alt+Shift) + key");
        text.AppendLine("Reverse:  Hyper (Ctrl+Alt+Shift+Win) + key");
        text.AppendLine(held != null
            ? $"Held key: {held} + key, {held} + Shift + key to reverse"
            : "Held key: off (Escape or Caps Lock can be turned on in Show Shortcuts...)");
        text.AppendLine();
        text.AppendLine($"{shortcutCount} shortcut{(shortcutCount == 1 ? "" : "s")} active");
        text.AppendLine($"Settings: {configFile}");
        text.AppendLine();
        text.AppendLine(copyright ?? "Copyright © 2026 Chris Moir");
        text.AppendLine("MIT License");
        text.AppendLine("https://github.com/Qisuk/ShortCutTool");
        return text.ToString();
    }

    private void ShowShortcutInformation()
    {
        using var form = CreateShortcutManagerForm();
        form.ShowDialog();
    }

    /// <summary>
    /// Builds the Shortcut Manager window. Sizes are written for 96 DPI and scaled to the
    /// display by <see cref="AutoScaleMode.Dpi"/>; buttons size themselves to their text.
    /// </summary>
    internal Form CreateShortcutManagerForm()
    {
        var uiFont = new Font("Segoe UI", 9F, FontStyle.Regular);

        var form = new Form
        {
            Text = "Shortcut Manager",
            Size = new Size(900, 600),
            MinimumSize = new Size(640, 400),
            StartPosition = FormStartPosition.CenterScreen,
            MinimizeBox = false,
            MaximizeBox = true,
            FormBorderStyle = FormBorderStyle.Sizable,
            Font = uiFont
        };
        form.SuspendLayout();
        form.AutoScaleDimensions = new SizeF(96F, 96F);
        form.AutoScaleMode = AutoScaleMode.Dpi;

        // Create DataGridView for shortcuts
        var dataGridView = new DataGridView
        {
            Dock = DockStyle.Fill,
            AutoGenerateColumns = false,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            ReadOnly = true,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = false,
            RowHeadersVisible = false,
            BackgroundColor = Color.White,
            BorderStyle = BorderStyle.None,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize
        };

        // Define columns
        dataGridView.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = "Key",
            DataPropertyName = "Key",
            Width = 50,
            AutoSizeMode = DataGridViewAutoSizeColumnMode.None
        });

        dataGridView.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = "Application",
            DataPropertyName = "ApplicationName",
            Width = 150,
            AutoSizeMode = DataGridViewAutoSizeColumnMode.None
        });

        dataGridView.Columns.Add(new DataGridViewTextBoxColumn
        {
            HeaderText = "Path",
            DataPropertyName = "ApplicationPath",
            AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill
        });

        dataGridView.Columns.Add(new DataGridViewCheckBoxColumn
        {
            HeaderText = "Forward",
            ToolTipText = "Meh + key, or held trigger + key",
            DataPropertyName = "UseMeh",
            AutoSizeMode = DataGridViewAutoSizeColumnMode.ColumnHeader
        });

        dataGridView.Columns.Add(new DataGridViewCheckBoxColumn
        {
            HeaderText = "Reverse",
            ToolTipText = "Hyper + key, or held trigger + Shift + key",
            DataPropertyName = "UseHyperForReverse",
            AutoSizeMode = DataGridViewAutoSizeColumnMode.ColumnHeader
        });

        // Bind data
        var bindingList = new BindingList<ShortcutDisplayModel>(
            _shortcuts.Select(s => new ShortcutDisplayModel(s)).ToList()
        );
        dataGridView.DataSource = bindingList;

        // Info and trigger setting at top
        var infoPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(12, 8, 12, 8),
            BackColor = Color.FromArgb(240, 240, 240)
        };

        var infoLabel = new Label
        {
            AutoSize = true,
            UseMnemonic = false, // show "&" literally
            Name = "infoLabel",
            Margin = new Padding(0, 0, 0, 6),
            Text = DescribeTriggers(_config.HoldTrigger)
        };

        var triggerRow = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Margin = Padding.Empty
        };
        var triggerLabel = new Label
        {
            Text = "Also trigger with:",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 6, 6, 0)
        };
        var triggerCombo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 260,
            Name = "triggerCombo"
        };
        triggerCombo.Items.AddRange(new object[] { "Meh / Hyper only", "Escape (hold)", "Caps Lock (hold)" });
        triggerCombo.SelectedIndex = (int)_config.HoldTrigger;
        triggerCombo.SelectedIndexChanged += (s, e) =>
        {
            _config.HoldTrigger = (HoldTrigger)triggerCombo.SelectedIndex;
            infoLabel.Text = DescribeTriggers(_config.HoldTrigger);
        };
        triggerRow.Controls.Add(triggerLabel);
        triggerRow.Controls.Add(triggerCombo);

        infoPanel.Controls.Add(infoLabel);
        infoPanel.Controls.Add(triggerRow);

        // One row of buttons at the bottom, sized to their text so none can end up off-screen.
        var buttonPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            Padding = new Padding(9, 8, 9, 8),
            Name = "buttonPanel"
        };

        Button MakeButton(string text, bool enabled = true) => new()
        {
            Text = text,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowOnly,
            MinimumSize = new Size(90, 32),
            Padding = new Padding(8, 2, 8, 2),
            Enabled = enabled
        };

        var addButton = MakeButton("Add Shortcut");
        addButton.Click += (s, e) => AddShortcut(form, bindingList);

        var editButton = MakeButton("Edit", enabled: false);
        editButton.Click += (s, e) => EditShortcut(dataGridView, bindingList);

        var removeButton = MakeButton("Remove", enabled: false);
        removeButton.Click += (s, e) => RemoveShortcut(dataGridView, bindingList);

        var saveButton = MakeButton("Save && Restart");
        saveButton.Margin = new Padding(24, 3, 3, 3); // small gap separates it from the list actions
        saveButton.Click += (s, e) => SaveAndRestart(bindingList);

        var closeButton = MakeButton("Close");
        closeButton.Click += (s, e) => form.Close();

        dataGridView.SelectionChanged += (s, e) =>
        {
            var hasSelection = dataGridView.SelectedRows.Count > 0;
            editButton.Enabled = hasSelection;
            removeButton.Enabled = hasSelection;
        };

        dataGridView.CellDoubleClick += (s, e) =>
        {
            if (e.RowIndex >= 0)
            {
                EditShortcut(dataGridView, bindingList);
            }
        };

        buttonPanel.Controls.AddRange(new Control[] { addButton, editButton, removeButton, saveButton, closeButton });

        form.Controls.Add(dataGridView);
        form.Controls.Add(infoPanel);
        form.Controls.Add(buttonPanel);
        form.AcceptButton = null;
        form.CancelButton = closeButton;

        form.ResumeLayout(false);
        form.PerformLayout();
        return form;
    }

    /// <summary>
    /// Explains which keys trigger shortcuts, for the Shortcut Manager header.
    /// </summary>
    internal static string DescribeTriggers(HoldTrigger holdTrigger)
    {
        var text = "Forward: Meh (Ctrl+Alt+Shift) + key     Reverse: Hyper (Ctrl+Alt+Shift+Win) + key";
        var held = holdTrigger switch
        {
            HoldTrigger.Escape => "Escape",
            HoldTrigger.CapsLock => "Caps Lock",
            _ => null
        };
        if (held != null)
        {
            text += $"\nOr hold {held}: {held} + key forward, {held} + Shift + key reverse. Tapped alone, {held} works as normal.";
        }
        return text + "\nChanges take effect after Save & Restart.";
    }

    private void AddShortcut(Form parentForm, BindingList<ShortcutDisplayModel> bindingList)
    {
        ShowShortcutDialog(null, bindingList, "Add Shortcut", "Add");
    }

    private void EditShortcut(DataGridView dataGridView, BindingList<ShortcutDisplayModel> bindingList)
    {
        if (dataGridView.SelectedRows.Count == 0) return;
        if (dataGridView.SelectedRows[0].DataBoundItem is not ShortcutDisplayModel selectedModel) return;

        var shortcutToEdit = _shortcuts.FirstOrDefault(s => s.Key == selectedModel.Key);

        if (shortcutToEdit != null)
        {
            ShowShortcutDialog(shortcutToEdit, bindingList, "Edit Shortcut", "Save");
        }
    }

    private void ShowShortcutDialog(ShortcutMapping? existingShortcut, BindingList<ShortcutDisplayModel> bindingList, string title, string okButtonText)
    {
        bool isEdit = existingShortcut != null;
        string? originalKey = existingShortcut?.Key;

        using var dialog = new Form
        {
            Text = title,
            Size = new Size(650, 350),
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false,
            MaximizeBox = false,
            Font = new Font("Segoe UI", 8.25F, FontStyle.Regular)
        };
        // Positions below are in 96-DPI pixels; scale them to the display like the manager window.
        dialog.SuspendLayout();
        dialog.AutoScaleDimensions = new SizeF(96F, 96F);
        dialog.AutoScaleMode = AutoScaleMode.Dpi;

        int yPos = 15;
        int labelWidth = 160;
        int fieldLeft = 180;
        int fieldWidth = 385;
        int controlHeight = 40;
        int spacing = 30;

        // Key
        var keyLabel = new Label 
        { 
            Text = "Key:", 
            Location = new Point(15, yPos + 3), 
            Width = labelWidth,
            Font = new Font("Segoe UI", 7.25F, FontStyle.Regular),
            AutoSize = false
        };
        var keyTextBox = new TextBox 
        { 
            Location = new Point(fieldLeft, yPos), 
            Width = 40, 
            Height = controlHeight,
            MaxLength = 1,
            Text = existingShortcut?.Key ?? "",
            Enabled = true, // Allow editing the key
            Font = new Font("Segoe UI", 7.25F, FontStyle.Regular)
        };
        dialog.Controls.Add(keyLabel);
        dialog.Controls.Add(keyTextBox);

        yPos += spacing;

        // Application Path
        var pathLabel = new Label 
        { 
            Text = "Application Path:", 
            Location = new Point(15, yPos + 3), 
            Width = labelWidth,
            Font = new Font("Segoe UI", 7.25F, FontStyle.Regular),
            AutoSize = false
        };
        var pathTextBox = new TextBox 
        { 
            Location = new Point(fieldLeft, yPos), 
            Width = fieldWidth - 75,
            Height = controlHeight,
            Text = existingShortcut?.ApplicationPath ?? "",
            Font = new Font("Segoe UI", 8.25F, FontStyle.Regular)
        };
        var browseButton = new Button 
        { 
            Text = "Browse...", 
            Location = new Point(fieldLeft + fieldWidth - 70, yPos - 1), 
            Width = 100,
            Height = 30,
            Font = new Font("Segoe UI", 7.25F, FontStyle.Regular)
        };
        browseButton.Click += (s, e) =>
        {
            using var openFileDialog = new OpenFileDialog
            {
                Filter = "Executable Files (*.exe)|*.exe|All Files (*.*)|*.*",
                Title = "Select Application",
                InitialDirectory = !string.IsNullOrEmpty(pathTextBox.Text) && File.Exists(pathTextBox.Text)
                    ? Path.GetDirectoryName(pathTextBox.Text)
                    : Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)
            };

            if (!string.IsNullOrEmpty(pathTextBox.Text) && File.Exists(pathTextBox.Text))
            {
                openFileDialog.FileName = pathTextBox.Text;
            }

            if (openFileDialog.ShowDialog(dialog) == DialogResult.OK)
            {
                pathTextBox.Text = openFileDialog.FileName;
            }
        };
        dialog.Controls.Add(pathLabel);
        dialog.Controls.Add(pathTextBox);
        dialog.Controls.Add(browseButton);

        yPos += spacing;

        // Working Directory
        var workDirLabel = new Label 
        { 
            Text = "Working Directory:", 
            Location = new Point(15, yPos + 3), 
            Width = labelWidth,
            Font = new Font("Segoe UI", 7.25F, FontStyle.Regular),
            AutoSize = false
        };
        var workDirTextBox = new TextBox 
        { 
            Location = new Point(fieldLeft, yPos), 
            Width = fieldWidth - 75,
            Height = controlHeight,
            Text = existingShortcut?.WorkingDirectory ?? "",
            Font = new Font("Segoe UI", 8.25F, FontStyle.Regular)
        };
        var browseDirButton = new Button 
        { 
            Text = "Browse...", 
            Location = new Point(fieldLeft + fieldWidth - 70, yPos - 1), 
            Width = 100,
            Height = 30,
            Font = new Font("Segoe UI", 7.25F, FontStyle.Regular)
        };
        browseDirButton.Click += (s, e) =>
        {
            using var folderBrowserDialog = new FolderBrowserDialog
            {
                Description = "Select Working Directory",
                ShowNewFolderButton = true,
                SelectedPath = !string.IsNullOrEmpty(workDirTextBox.Text) && Directory.Exists(workDirTextBox.Text)
                    ? workDirTextBox.Text
                    : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            };

            if (folderBrowserDialog.ShowDialog(dialog) == DialogResult.OK)
            {
                workDirTextBox.Text = folderBrowserDialog.SelectedPath;
            }
        };
        dialog.Controls.Add(workDirLabel);
        dialog.Controls.Add(workDirTextBox);
        dialog.Controls.Add(browseDirButton);

        yPos += spacing + 15;

        // Use Meh
        var mehCheckBox = new CheckBox 
        { 
            Text = "Forward: Meh + key (or held trigger + key)",
            Location = new Point(fieldLeft, yPos),
            Width = 420,
            Height = controlHeight,
            Checked = existingShortcut?.UseMeh ?? true,
            Font = new Font("Segoe UI", 8.25F, FontStyle.Regular)
        };
        dialog.Controls.Add(mehCheckBox);

        yPos += 50;

        // Use Hyper for Reverse
        var hyperCheckBox = new CheckBox 
        { 
            Text = "Reverse: Hyper + key (or held trigger + Shift + key)",
            Location = new Point(fieldLeft, yPos),
            Width = 420,
            Height = controlHeight,
            Checked = existingShortcut?.UseHyperForReverse ?? true,
            Font = new Font("Segoe UI", 8.25F, FontStyle.Regular)
        };
        dialog.Controls.Add(hyperCheckBox);

        yPos += 45;

        // Buttons
        var okButton = new Button
        {
            Text = okButtonText,
            DialogResult = DialogResult.OK,
            Size = new Size(90, 28),
            Location = new Point(fieldLeft + fieldWidth - 186, yPos),
            Font = new Font("Segoe UI", 7.25F, FontStyle.Regular)
        };
        var cancelButton = new Button
        {
            Text = "Cancel",
            DialogResult = DialogResult.Cancel,
            Size = new Size(90, 28),
            Location = new Point(fieldLeft + fieldWidth - 90, yPos),
            Font = new Font("Segoe UI", 7.25F, FontStyle.Regular)
        };

        dialog.Controls.Add(okButton);
        dialog.Controls.Add(cancelButton);
        dialog.AcceptButton = okButton;
        dialog.CancelButton = cancelButton;
        dialog.ResumeLayout(false);

        if (dialog.ShowDialog() == DialogResult.OK)
        {
            var key = keyTextBox.Text.Trim().ToUpperInvariant();
            var path = pathTextBox.Text.Trim();
            var workDir = workDirTextBox.Text.Trim();

            // Validate key
            var keyValidation = ConfigValidator.ValidateKey(key);
            if (!keyValidation.IsValid)
            {
                MessageBox.Show(keyValidation.ErrorMessage, "Invalid Key", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            // Validate path
            var pathValidation = ConfigValidator.ValidatePath(path, "Application path");
            if (!pathValidation.IsValid)
            {
                MessageBox.Show(pathValidation.ErrorMessage, "Invalid Path", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            // Validate working directory
            if (!string.IsNullOrEmpty(workDir))
            {
                var workDirValidation = ConfigValidator.ValidateWorkingDirectory(workDir);
                if (!workDirValidation.IsValid)
                {
                    MessageBox.Show(workDirValidation.ErrorMessage, "Invalid Working Directory", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }

            // Check for duplicate key (but allow same key if editing)
            if (bindingList.Any(s => s.Key.Equals(key, StringComparison.OrdinalIgnoreCase) && key != originalKey))
            {
                MessageBox.Show($"A shortcut with key '{key}' already exists.", "Duplicate Key", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (isEdit && existingShortcut != null)
            {
                // Update existing shortcut (including key if changed)
                existingShortcut.Key = key;
                existingShortcut.ApplicationPath = path;
                existingShortcut.WorkingDirectory = workDir;
                existingShortcut.UseMeh = mehCheckBox.Checked;
                existingShortcut.UseHyperForReverse = hyperCheckBox.Checked;

                // Refresh the display
                var modelToUpdate = bindingList.FirstOrDefault(m => m.Key == originalKey);
                if (modelToUpdate != null)
                {
                    var index = bindingList.IndexOf(modelToUpdate);
                    bindingList[index] = new ShortcutDisplayModel(existingShortcut);
                }

                MessageBox.Show("Shortcut updated. Click 'Save & Restart' to apply changes.", "Success", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else
            {
                // Add new shortcut
                var newShortcut = new ShortcutMapping
                {
                    Key = key,
                    ApplicationPath = path,
                    WorkingDirectory = workDir,
                    UseMeh = mehCheckBox.Checked,
                    UseHyperForReverse = hyperCheckBox.Checked
                };

                _shortcuts.Add(newShortcut);
                bindingList.Add(new ShortcutDisplayModel(newShortcut));

                MessageBox.Show("Shortcut added. Click 'Save & Restart' to apply changes.", "Success", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
    }

    private void RemoveShortcut(DataGridView dataGridView, BindingList<ShortcutDisplayModel> bindingList)
    {
        if (dataGridView.SelectedRows.Count == 0) return;
        if (dataGridView.SelectedRows[0].DataBoundItem is not ShortcutDisplayModel selectedModel) return;

        var result = MessageBox.Show(
            $"Remove shortcut for key '{selectedModel.Key}'?",
            "Confirm Remove",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question);

        if (result == DialogResult.Yes)
        {
            var shortcutToRemove = _shortcuts.FirstOrDefault(s => s.Key == selectedModel.Key);
            if (shortcutToRemove != null)
            {
                _shortcuts.Remove(shortcutToRemove);
                bindingList.Remove(selectedModel);
                MessageBox.Show("Shortcut removed. Click 'Save & Restart' to apply changes.", "Success", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
    }

    private void SaveAndRestart(BindingList<ShortcutDisplayModel> bindingList)
    {
        try
        {
            ConfigStore.Save(_config);
            Log.Info($"Saved {_shortcuts.Count} shortcut(s), hold trigger {_config.HoldTrigger}, to {AppPaths.ConfigFile}");

            var result = MessageBox.Show(
                "Configuration saved. The application needs to restart to apply changes.\n\nRestart now?",
                "Restart Required",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);

            if (result == DialogResult.Yes)
            {
                Application.Restart();
                Environment.Exit(0);
            }
        }
        catch (Exception ex)
        {
            Log.Error("Error saving configuration", ex);
            MessageBox.Show($"Error saving configuration: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // Helper class for DataGridView binding
    private class ShortcutDisplayModel
    {
        private readonly ShortcutMapping _mapping;

        public ShortcutDisplayModel(ShortcutMapping mapping)
        {
            _mapping = mapping;
        }

        public string Key => _mapping.Key;
        public string ApplicationName => Path.GetFileNameWithoutExtension(_mapping.ApplicationPath);
        public string ApplicationPath => _mapping.ApplicationPath;
        public bool UseMeh => _mapping.UseMeh;
        public bool UseHyperForReverse => _mapping.UseHyperForReverse;
    }

    private void OnExit(object? sender, EventArgs e)
    {
        _trayIcon.Visible = false;
        Application.Exit();
    }

    private void OnSessionEnded(object? sender, SessionEndedEventArgs e)
    {
        Log.Info($"Session ending ({e.Reason}); exiting");
        _trayIcon.Visible = false;
        Application.Exit();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            SystemEvents.SessionEnded -= OnSessionEnded;
            _trayIcon?.Dispose();
        }
        base.Dispose(disposing);
    }
}
