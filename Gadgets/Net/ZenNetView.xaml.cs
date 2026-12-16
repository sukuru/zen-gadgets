using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Button = System.Windows.Controls.Button;
using Clipboard = System.Windows.Clipboard;
using UserControl = System.Windows.Controls.UserControl;

namespace ZenGadgets.Gadgets.Net;

public partial class ZenNetView : UserControl
{
    private sealed class WolRowVm
    {
        public WolTarget Target { get; init; } = new();
        public string Name => Target.Name;
        public string MetaText => $"MAC: {Target.MacAddress}   |   Broadcast: {Target.BroadcastIp}:{Target.Port}";
    }

    private List<PortEntry> _allPorts = new();
    private List<WolTarget> _wolTargets = new();

    public ZenNetView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            RefreshPorts();
            RefreshAdapters();
            RefreshWol();
        };
    }

    private void RefreshPorts()
    {
        _allPorts = ZenNetEngine.GetActivePorts(ChkListenOnly.IsChecked == true);
        ApplyPortFilter();
    }

    private void ApplyPortFilter()
    {
        string q = (TxtPortFilter?.Text ?? "").Trim();
        var filtered = string.IsNullOrEmpty(q)
            ? _allPorts
            : _allPorts.Where(p =>
                p.LocalPort.ToString().Contains(q, StringComparison.OrdinalIgnoreCase) ||
                p.ProcessName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                p.Protocol.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                p.Pid.ToString().Contains(q)).ToList();

        GridPorts.ItemsSource = filtered;
        TxtStatus.Text = $"ポート表示中: {filtered.Count} 件";
    }

    private void RefreshAdapters()
    {
        GridAdapters.ItemsSource = ZenNetEngine.GetLocalAdapters();
    }

    private void RefreshWol()
    {
        _wolTargets = ZenNetEngine.LoadWolTargets();
        WolList.ItemsSource = _wolTargets.Select(t => new WolRowVm { Target = t }).ToList();
    }

    private void TxtPortFilter_TextChanged(object sender, TextChangedEventArgs e) => ApplyPortFilter();
    private void ChkListenOnly_Click(object sender, RoutedEventArgs e) => RefreshPorts();
    private void BtnRefreshPorts_Click(object sender, RoutedEventArgs e) => RefreshPorts();
    private void BtnRefreshAdapters_Click(object sender, RoutedEventArgs e) => RefreshAdapters();

    private void BtnKillPort_Click(object sender, RoutedEventArgs e)
    {
        if (GridPorts.SelectedItem is not PortEntry entry)
        {
            TxtStatus.Text = "終了するプロセス行を先に選択してください。";
            return;
        }
        var (ok, msg) = ZenNetEngine.KillProcess(entry.Pid);
        TxtStatus.Text = msg;
        if (ok) RefreshPorts();
    }

    private void BtnAddWol_Click(object sender, RoutedEventArgs e)
    {
        string name = (TxtWolName.Text ?? "").Trim();
        string mac = (TxtWolMac.Text ?? "").Trim();
        string ip = (TxtWolIp.Text ?? "255.255.255.255").Trim();
        if (string.IsNullOrWhiteSpace(mac))
        {
            TxtStatus.Text = "MAC アドレスを入力してください。";
            return;
        }
        _wolTargets.Add(new WolTarget
        {
            Name = string.IsNullOrWhiteSpace(name) ? mac : name,
            MacAddress = mac,
            BroadcastIp = string.IsNullOrWhiteSpace(ip) ? "255.255.255.255" : ip,
            Port = 9
        });
        ZenNetEngine.SaveWolTargets(_wolTargets);
        TxtWolName.Text = "";
        TxtWolMac.Text = "";
        RefreshWol();
        TxtStatus.Text = "Wake-on-LAN 対象を登録しました。";
    }

    private void BtnSendQuickWol_Click(object sender, RoutedEventArgs e)
    {
        var (_, msg) = ZenNetEngine.SendWakeOnLan(TxtWolMac.Text, TxtWolIp.Text);
        TxtStatus.Text = msg;
    }

    private void BtnSendSavedWol_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is WolRowVm vm)
        {
            var (_, msg) = ZenNetEngine.SendWakeOnLan(vm.Target.MacAddress, vm.Target.BroadcastIp, vm.Target.Port);
            TxtStatus.Text = msg;
        }
    }

    private void BtnDeleteWol_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is WolRowVm vm)
        {
            _wolTargets.RemoveAll(t => t.Id == vm.Target.Id);
            ZenNetEngine.SaveWolTargets(_wolTargets);
            RefreshWol();
            TxtStatus.Text = $"削除しました: {vm.Name}";
        }
    }

    private async void BtnCheckPublicIp_Click(object sender, RoutedEventArgs e)
    {
        BtnCheckPublicIp.IsEnabled = false;
        TxtPublicIp.Text = "取得中…";
        var (ok, ip) = await ZenNetEngine.FetchPublicIpAsync();
        TxtPublicIp.Text = ip;
        if (ok)
        {
            try { Clipboard.SetText(ip); } catch { }
            TxtStatus.Text = $"グローバル IP を取得しました: {ip}（コピー済み）";
        }
        else
        {
            TxtStatus.Text = ip;
        }
        BtnCheckPublicIp.IsEnabled = true;
    }
}
