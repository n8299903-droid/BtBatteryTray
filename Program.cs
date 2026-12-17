using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Management;
using System.Text.Json;
using System.Windows.Forms;

namespace BtBatteryTray;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new TrayAppContext());
    }
}

internal sealed class TrayAppContext : ApplicationContext
{
    private readonly NotifyIcon tray;
    private readonly ToolStripMenuItem statusItem;
    private readonly string dataPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "BtBatteryTray", "battery_overrides.json");
    private Dictionary<string, int> overrides = new(StringComparer.OrdinalIgnoreCase);
    private List<DeviceRow> devices = new();

    public TrayAppContext()
    {
        LoadOverrides();
        var menu = new ContextMenuStrip();
        statusItem = new ToolStripMenuItem("Загрузка устройств…") { Enabled = false };
        menu.Items.Add(statusItem);
        menu.Items.Add("Открыть список устройств", null, (_, _) => ShowWindow());
        menu.Items.Add("Обновить", null, (_, _) => RefreshDevices());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Выход", null, (_, _) => ExitThread());

        tray = new NotifyIcon
        {
            Icon = SystemIcons.Information,
            Text = "BtBatteryTray",
            ContextMenuStrip = menu,
            Visible = true
        };
        tray.DoubleClick += (_, _) => ShowWindow();
        RefreshDevices();
    }

    private void LoadOverrides()
    {
        try
        {
            if (File.Exists(dataPath))
                overrides = JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllText(dataPath))
                    ?? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        }
        catch { overrides = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase); }
    }

    private void SaveOverrides()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(dataPath)!);
        File.WriteAllText(dataPath, JsonSerializer.Serialize(overrides, new JsonSerializerOptions { WriteIndented = true }));
    }

    private void RefreshDevices()
    {
        var found = new Dictionary<string, DeviceRow>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, PNPDeviceID, Status FROM Win32_PnPEntity WHERE PNPDeviceID IS NOT NULL");
            foreach (ManagementObject item in searcher.Get())
            {
                var name = item["Name"]?.ToString();
                var id = item["PNPDeviceID"]?.ToString();
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(id)) continue;
                var upper = id.ToUpperInvariant();
                var isRelevant = upper.Contains("BTH") || upper.Contains("BLUETOOTH") ||
                                 upper.Contains("HID") || upper.Contains("USB");
                if (!isRelevant) continue;
                found[id] = new DeviceRow(name, id, overrides.TryGetValue(id, out var level) ? level : null);
            }
        }
        catch (Exception ex)
        {
            tray.ShowBalloonTip(3000, "BtBatteryTray", "Не удалось получить список устройств: " + ex.Message,
                ToolTipIcon.Warning);
        }

        devices = found.Values.OrderBy(x => x.Name).ToList();
        statusItem.Text = $"Устройств найдено: {devices.Count}";
        tray.Text = $"BtBatteryTray: {devices.Count} устройств";
    }

    private void ShowWindow()
    {
        var form = new DeviceForm(devices, SetOverride, RefreshDevices);
        form.Show();
        form.Activate();
    }

    private void SetOverride(string id, int? level)
    {
        if (level is null) overrides.Remove(id);
        else overrides[id] = level.Value;
        SaveOverrides();
        RefreshDevices();
    }

    protected override void ExitThreadCore()
    {
        tray.Visible = false;
        tray.Dispose();
        base.ExitThreadCore();
    }
}

internal sealed record DeviceRow(string Name, string Id, int? Battery);

internal sealed class DeviceForm : Form
{
    private readonly ListView list = new();
    private readonly List<DeviceRow> rows;
    private readonly Action<string, int?> setOverride;
    private readonly Action refresh;

    public DeviceForm(List<DeviceRow> devices, Action<string, int?> setOverride, Action refresh)
    {
        rows = devices;
        this.setOverride = setOverride;
        this.refresh = refresh;
        Text = "BtBatteryTray";
        Width = 680;
        Height = 440;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(28, 25, 38);
        ForeColor = Color.White;

        var header = new Label
        {
            Text = "Устройства Bluetooth и USB / 2,4 ГГц",
            Dock = DockStyle.Top,
            Height = 48,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = new Font("Segoe UI", 13, FontStyle.Bold),
            Padding = new Padding(12, 0, 0, 0),
            ForeColor = Color.White
        };
        list.Dock = DockStyle.Fill;
        list.View = View.Details;
        list.FullRowSelect = true;
        list.GridLines = true;
        list.BackColor = Color.FromArgb(39, 35, 52);
        list.ForeColor = Color.White;
        list.Columns.Add("Устройство", 330);
        list.Columns.Add("Заряд", 100);
        list.Columns.Add("Источник", 180);

        foreach (var row in rows)
        {
            var item = new ListViewItem(row.Name);
            item.SubItems.Add(row.Battery is int b ? $"{b}%" : "Неизвестен");
            item.SubItems.Add(row.Battery is null ? "Не задан" : "Вручную");
            item.Tag = row;
            list.Items.Add(item);
        }

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 54, Padding = new Padding(10), BackColor = BackColor };
        var set = new Button { Text = "Задать заряд", AutoSize = true };
        var clear = new Button { Text = "Сбросить заряд", AutoSize = true };
        var update = new Button { Text = "Обновить", AutoSize = true };
        set.Click += (_, _) => EditSelected();
        clear.Click += (_, _) => ClearSelected();
        update.Click += (_, _) => { refresh(); Close(); };
        buttons.Controls.AddRange(new Control[] { set, clear, update });
        Controls.Add(list);
        Controls.Add(buttons);
        Controls.Add(header);
    }

    private DeviceRow? Selected => list.SelectedItems.Count == 0 ? null : list.SelectedItems[0].Tag as DeviceRow;

    private void EditSelected()
    {
        var row = Selected;
        if (row is null) { MessageBox.Show(this, "Сначала выбери устройство."); return; }
        using var dialog = new BatteryDialog(row.Name, row.Battery);
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            setOverride(row.Id, dialog.Level);
            Close();
        }
    }

    private void ClearSelected()
    {
        var row = Selected;
        if (row is null) { MessageBox.Show(this, "Сначала выбери устройство."); return; }
        setOverride(row.Id, null);
        Close();
    }
}

internal sealed class BatteryDialog : Form
{
    public int Level => (int)slider.Value;

    public BatteryDialog(string deviceName, int? current)
    {
        Text = "Заряд устройства";
        Width = 360;
        Height = 190;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;

        var name = new Label { Text = deviceName, Dock = DockStyle.Top, Height = 42, Padding = new Padding(10), AutoEllipsis = true };
        var slider = new TrackBar { Minimum = 0, Maximum = 100, TickFrequency = 10, Value = Math.Clamp(current ?? 50, 0, 100), Dock = DockStyle.Top };
        this.slider = slider;
        var value = new Label { Text = $"{slider.Value}%", Dock = DockStyle.Top, Height = 24, TextAlign = ContentAlignment.MiddleCenter };
        slider.ValueChanged += (_, _) => value.Text = $"{slider.Value}%";
        var ok = new Button { Text = "Сохранить", DialogResult = DialogResult.OK, Dock = DockStyle.Bottom, Height = 34 };
        Controls.Add(ok);
        Controls.Add(value);
        Controls.Add(slider);
        Controls.Add(name);
        AcceptButton = ok;
    }

    private readonly TrackBar slider;
}
