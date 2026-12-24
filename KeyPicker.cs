using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace PawTap
{
    internal sealed class KeyPicker
    {
        readonly Window view;
        readonly Dictionary<int, RadioButton> buttons = new Dictionary<int, RadioButton>();
        readonly int[] values;
        int target;

        T Part<T>(string name) where T : class { return (T)view.FindName(name); }

        public KeyPicker(Window owner, Settings settings)
        {
            values = new int[] { settings.Key, settings.KeyboardHotkey, settings.MouseHotkey };
            using (Stream xaml = typeof(KeyPicker).Assembly.GetManifestResourceStream("KeyPicker.xaml"))
                view = (Window)XamlReader.Load(xaml);
            view.Owner = owner;
            view.Icon = owner.Icon;
            view.MaxHeight = SystemParameters.WorkArea.Height;
            var groups = Part<StackPanel>("Groups");
            string group = null;
            WrapPanel row = null;
            foreach (TapKey key in TapKey.All)
            {
                if (group != key.Group)
                {
                    group = key.Group;
                    groups.Children.Add(new TextBlock { Text = group, FontWeight = FontWeights.DemiBold,
                        Margin = new Thickness(3, 7, 0, 4) });
                    row = new WrapPanel();
                    groups.Children.Add(row);
                }
                int width = key.Name.Length <= 3 ? 47 : key.Name.Length <= 7 && key.Vk < 0xA6 ? 71 : 94;
                var button = new RadioButton { GroupName = "Key", Style = (Style)view.Resources["Choice"],
                    Content = new TextBlock { Text = key.Name }, Tag = key.Code,
                    Height = 32, Width = width - 6, Margin = new Thickness(3) };
                button.Checked += SelectKey;
                buttons.Add(key.Code, button);
                row.Children.Add(button);
            }
            Part<RadioButton>("Simulated").Checked += delegate { SelectTarget(0); };
            Part<RadioButton>("KeyboardToggle").Checked += delegate { SelectTarget(1); };
            Part<RadioButton>("MouseToggle").Checked += delegate { SelectTarget(2); };
            Part<Button>("Defaults").Click += delegate
            {
                values[0] = TapKey.F15;
                values[1] = TapKey.F8;
                values[2] = TapKey.F9;
                SelectTarget(target);
            };
            Part<Button>("Apply").Click += delegate { view.DialogResult = true; };
        }

        public bool Edit(Settings settings, bool shortcuts)
        {
            Part<RadioButton>(shortcuts ? "KeyboardToggle" : "Simulated").IsChecked = true;
            view.Loaded += delegate { SelectTarget(target); };
            if (view.ShowDialog() != true) return false;
            settings.Key = values[0];
            settings.KeyboardHotkey = values[1];
            settings.MouseHotkey = values[2];
            return true;
        }

        void SelectTarget(int index)
        {
            target = index;
            // RegisterHotKey receives a virtual key, so both Enter keys share a shortcut.
            buttons[TapKey.NumEnter].Visibility = target == 0 ? Visibility.Visible : Visibility.Collapsed;
            RadioButton selected = buttons[values[target]];
            selected.IsChecked = true;
            selected.BringIntoView();
            Refresh();
        }

        void SelectKey(object sender, RoutedEventArgs e)
        {
            values[target] = (int)((RadioButton)sender).Tag;
            Refresh();
        }

        void Refresh()
        {
            TapKey simulated = TapKey.Find(values[0]);
            Part<TextBlock>("SimulatedName").Text = simulated.Name;
            Part<TextBlock>("KeyboardName").Text = TapKey.Find(values[1]).Name;
            Part<TextBlock>("MouseName").Text = TapKey.Find(values[2]).Name;
            bool duplicate = values[1] == values[2];
            Part<Button>("Apply").IsEnabled = !duplicate;
            string hint = target == 0 ? "应用后，前台窗口也会收到模拟按键。请留意回车、删除和系统键的作用。" :
                "启停键在所有窗口生效，可能占用原按键。主键盘和小键盘的回车共用同一个启停键。";
            if (duplicate) hint = "键盘和鼠标不能使用同一个启停键，请为其中一项另选按键。";
            else if (values[1] == simulated.Vk || values[2] == simulated.Vk)
                hint = "模拟按键与启停键相同，" + (values[1] == simulated.Vk ? "键盘将用 Ctrl+Alt+F8" :
                    "鼠标将用 Ctrl+Alt+F9") + " 启停。实际快捷键以主窗口为准。";
            else if (target != 0 && (values[target] == TapKey.F12 || TapKey.Find(values[target]).IsModifier))
                hint = "此启停键仍会传递给前台窗口。使用它时，原有功能也可能触发。";
            Part<TextBlock>("Hint").Text = hint;
        }
    }
}
