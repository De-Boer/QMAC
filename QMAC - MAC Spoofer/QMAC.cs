using System;
using System.Collections.Generic;
using System.Drawing;
using System.Management;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("QMAC")]
[assembly: AssemblyProduct("QMAC - MAC Spoofer")]
[assembly: AssemblyVersion("1.0.0.0")]

namespace Qmac
{
    public class Adapter
    {
        public string Name;
        public string Description;
        public string Guid;
        public string Current;
        public string Permanent;
        public bool IsWifi;

        public override string ToString()
        {
            return Name + "  -  " + Description;
        }
    }

    public static class Net
    {
        const string ClassKey = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}";
        const string ValueName = "NetworkAddress";

        // Physical network cards only; virtual adapters (VPN, Hyper-V) are skipped.
        public static List<Adapter> List()
        {
            List<Adapter> result = new List<Adapter>();
            using (ManagementObjectSearcher s = new ManagementObjectSearcher(
                @"root\StandardCimv2", "SELECT * FROM MSFT_NetAdapter WHERE HardwareInterface = TRUE"))
            {
                foreach (ManagementObject o in s.Get())
                {
                    Adapter a = new Adapter();
                    a.Name = Convert.ToString(o["Name"]);
                    a.Description = Convert.ToString(o["InterfaceDescription"]);
                    a.Guid = Convert.ToString(o["InterfaceGuid"]);
                    a.Permanent = Format(Convert.ToString(o["PermanentAddress"]));
                    a.IsWifi = Convert.ToInt32(o["NdisPhysicalMedium"]) == 9;
                    a.Current = CurrentMac(a.Guid);
                    result.Add(a);
                }
            }
            return result;
        }

        public static string CurrentMac(string guid)
        {
            foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (string.Equals(n.Id, guid, StringComparison.OrdinalIgnoreCase))
                    return Format(n.GetPhysicalAddress().ToString());
            }
            return "";
        }

        public static string Format(string mac)
        {
            string clean = Clean(mac);
            if (clean.Length != 12) return "";
            string[] parts = new string[6];
            for (int i = 0; i < 6; i++) parts[i] = clean.Substring(i * 2, 2);
            return string.Join("-", parts);
        }

        static string Clean(string mac)
        {
            return Regex.Replace(mac ?? "", @"[\s:\-\.]", "").ToUpperInvariant();
        }

        // Returns null if the address is usable, otherwise the error message.
        public static string Validate(string mac, bool wifi)
        {
            string clean = Clean(mac);
            if (!Regex.IsMatch(clean, "^[0-9A-F]{12}$"))
                return "A MAC address consists of 12 hexadecimal characters, for example 02-1A-2B-3C-4D-5E.";
            if (clean == "000000000000")
                return "An address of all zeros is not valid.";
            int first = Convert.ToInt32(clean.Substring(0, 2), 16);
            if ((first & 1) != 0)
                return "The second character must be even (otherwise it is a multicast address).";
            if (wifi && (first & 2) == 0)
                return "For Wi-Fi the second character must be 2, 6, A or E.";
            return null;
        }

        public static string RandomMac()
        {
            byte[] b = new byte[6];
            using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider()) rng.GetBytes(b);
            b[0] = (byte)((b[0] & 0xFC) | 0x02); // unicast + locally administered
            return BitConverter.ToString(b);
        }

        static string FindDriverKey(string guid)
        {
            using (RegistryKey root = Registry.LocalMachine.OpenSubKey(ClassKey))
            {
                foreach (string sub in root.GetSubKeyNames())
                {
                    if (!Regex.IsMatch(sub, @"^\d{4}$")) continue;
                    using (RegistryKey k = root.OpenSubKey(sub))
                    {
                        if (string.Equals(k.GetValue("NetCfgInstanceId") as string, guid, StringComparison.OrdinalIgnoreCase))
                            return ClassKey + "\\" + sub;
                    }
                }
            }
            throw new Exception("The registry key of this adapter was not found.");
        }

        // mac == null means: back to the factory address.
        public static void Apply(Adapter a, string mac)
        {
            using (RegistryKey key = Registry.LocalMachine.OpenSubKey(FindDriverKey(a.Guid), true))
            {
                object previous = key.GetValue(ValueName);
                if (mac == null) key.DeleteValue(ValueName, false);
                else key.SetValue(ValueName, Clean(mac), RegistryValueKind.String);

                try
                {
                    Restart(a.Guid);
                }
                catch
                {
                    if (previous == null) key.DeleteValue(ValueName, false);
                    else key.SetValue(ValueName, previous);
                    throw;
                }
            }
        }

        static void Restart(string guid)
        {
            using (ManagementObjectSearcher s = new ManagementObjectSearcher(
                "SELECT * FROM Win32_NetworkAdapter WHERE GUID = '" + guid + "'"))
            {
                foreach (ManagementObject o in s.Get())
                {
                    uint off = (uint)o.InvokeMethod("Disable", null);
                    if (off != 0) throw new Exception("Disabling the adapter failed (code " + off + ").");

                    Thread.Sleep(1500);

                    // Try a few times, so the adapter does not stay disabled.
                    uint on = 1;
                    for (int i = 0; i < 5 && on != 0; i++)
                    {
                        if (i > 0) Thread.Sleep(2000);
                        on = (uint)o.InvokeMethod("Enable", null);
                    }
                    if (on != 0)
                        throw new Exception("Re-enabling the adapter failed (code " + on +
                            "). Turn it on via Settings > Network & internet > Advanced network settings.");
                    return;
                }
            }
            throw new Exception("Adapter not found.");
        }

        public static string WaitForMac(string guid)
        {
            for (int i = 0; i < 30; i++)
            {
                string mac = CurrentMac(guid);
                if (mac != "") return mac;
                Thread.Sleep(500);
            }
            return "";
        }
    }

    public class MainForm : Form
    {
        readonly ComboBox adapters = new ComboBox();
        readonly Label current = new Label();
        readonly Label permanent = new Label();
        readonly TextBox input = new TextBox();
        readonly Button random = new Button();
        readonly Button apply = new Button();
        readonly Button restore = new Button();
        readonly Button refresh = new Button();
        readonly Label status = new Label();

        public MainForm()
        {
            SuspendLayout();
            Text = "QMAC - MAC Spoofer";
            Font = new Font("Segoe UI", 9F);
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(460, 270);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;

            AddLabel("Adapter", 16, 19);
            adapters.DropDownStyle = ComboBoxStyle.DropDownList;
            Place(adapters, 130, 16, 314, 23);
            adapters.DropDownWidth = 460;

            AddLabel("Current MAC", 16, 57);
            current.Font = new Font("Consolas", 10F, FontStyle.Bold);
            Place(current, 130, 56, 200, 20);

            AddLabel("Factory MAC", 16, 85);
            permanent.Font = new Font("Consolas", 10F);
            Place(permanent, 130, 84, 200, 20);

            AddLabel("New MAC", 16, 121);
            input.Font = new Font("Consolas", 10F);
            input.CharacterCasing = CharacterCasing.Upper;
            input.MaxLength = 17;
            Place(input, 130, 118, 200, 23);

            random.Text = "Random";
            Place(random, 340, 117, 104, 27);

            apply.Text = "Apply";
            Place(apply, 130, 160, 150, 32);
            restore.Text = "Restore original";
            Place(restore, 294, 160, 150, 32);
            refresh.Text = "Refresh";
            Place(refresh, 16, 160, 100, 32);

            Place(status, 16, 206, 428, 52);

            adapters.SelectedIndexChanged += delegate { ShowSelected(); };
            random.Click += delegate { input.Text = Net.RandomMac(); };
            refresh.Click += delegate { LoadAdapters(); };
            apply.Click += async delegate { await Change(false); };
            restore.Click += async delegate { await Change(true); };

            ResumeLayout(false);
            PerformLayout();

            input.Text = Net.RandomMac();
            LoadAdapters();
        }

        void AddLabel(string text, int x, int y)
        {
            Label l = new Label();
            l.Text = text;
            l.AutoSize = true;
            l.Location = new Point(x, y);
            Controls.Add(l);
        }

        void Place(Control c, int x, int y, int w, int h)
        {
            c.SetBounds(x, y, w, h);
            Controls.Add(c);
        }

        Adapter Selected
        {
            get { return adapters.SelectedItem as Adapter; }
        }

        void LoadAdapters()
        {
            string keep = Selected == null ? null : Selected.Guid;
            adapters.Items.Clear();
            try
            {
                foreach (Adapter a in Net.List()) adapters.Items.Add(a);
            }
            catch (Exception ex)
            {
                status.Text = "Could not list adapters: " + ex.Message;
            }

            // Previous choice, otherwise the first adapter that is connected.
            int index = adapters.Items.Count > 0 ? 0 : -1;
            for (int i = 0; i < adapters.Items.Count; i++)
            {
                Adapter a = (Adapter)adapters.Items[i];
                if (a.Guid == keep) { index = i; break; }
                if (keep == null && IsUp(a.Guid)) { index = i; break; }
            }
            adapters.SelectedIndex = index;
            ShowSelected();
        }

        static bool IsUp(string guid)
        {
            foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces())
                if (string.Equals(n.Id, guid, StringComparison.OrdinalIgnoreCase))
                    return n.OperationalStatus == OperationalStatus.Up;
            return false;
        }

        void ShowSelected()
        {
            Adapter a = Selected;
            current.Text = a == null ? "-" : (a.Current == "" ? "(disabled)" : a.Current);
            permanent.Text = a == null || a.Permanent == "" ? "-" : a.Permanent;
            apply.Enabled = restore.Enabled = a != null;
        }

        async Task Change(bool toOriginal)
        {
            Adapter a = Selected;
            if (a == null) return;

            string mac = null;
            if (!toOriginal)
            {
                string error = Net.Validate(input.Text, a.IsWifi);
                if (error != null)
                {
                    MessageBox.Show(this, error, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                mac = Net.Format(input.Text);
            }

            SetBusy(true);
            status.Text = "Working... the connection will drop for a moment.";
            try
            {
                string now = await Task.Run(delegate
                {
                    Net.Apply(a, mac);
                    return Net.WaitForMac(a.Guid);
                });
                LoadAdapters();

                string expected = mac ?? a.Permanent;
                if (now == "")
                    status.Text = "Set, but the address cannot be read yet. Click Refresh in a moment.";
                else if (expected == "" || now == expected)
                    status.Text = "Success. The MAC address is now " + now + ".";
                else
                    status.Text = "Not changed: the address is still " + now + ". " +
                        (a.IsWifi
                            ? "Turn off 'Random hardware addresses' in the Wi-Fi settings and try again."
                            : "The driver of this adapter ignores the setting.");
            }
            catch (Exception ex)
            {
                LoadAdapters();
                status.Text = "Error: " + ex.Message;
            }
            finally
            {
                SetBusy(false);
            }
        }

        void SetBusy(bool busy)
        {
            UseWaitCursor = busy;
            adapters.Enabled = input.Enabled = random.Enabled = refresh.Enabled = !busy;
            apply.Enabled = restore.Enabled = !busy && Selected != null;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // Do not close while the adapter is disabled.
            if (UseWaitCursor && e.CloseReason == CloseReason.UserClosing) e.Cancel = true;
            base.OnFormClosing(e);
        }

        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
}
