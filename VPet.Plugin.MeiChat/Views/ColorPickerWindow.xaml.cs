using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace VPet.Plugin.MeiChat.Views
{
    public partial class ColorPickerWindow : Window
    {
        private bool _loaded;

        /// <summary>用户选中的颜色（#RRGGBB 格式）</summary>
        public string? SelectedColor { get; private set; }

        public ColorPickerWindow(string currentHex)
        {
            InitializeComponent();
            Owner ??= Application.Current?.MainWindow;

            // 解析当前颜色
            byte r = 128, g = 128, b = 128;
            try
            {
                if (!string.IsNullOrWhiteSpace(currentHex) && currentHex.Length >= 7)
                {
                    var hex = currentHex.TrimStart('#');
                    if (hex.Length >= 6)
                    {
                        r = System.Convert.ToByte(hex[..2], 16);
                        g = System.Convert.ToByte(hex[2..4], 16);
                        b = System.Convert.ToByte(hex[4..6], 16);
                    }
                }
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] {ex.Message}"); }

            // 先禁用事件再设值，避免构造时触发 ValueChanged
            RSlider.ValueChanged -= Slider_ValueChanged;
            GSlider.ValueChanged -= Slider_ValueChanged;
            BSlider.ValueChanged -= Slider_ValueChanged;
            RSlider.Value = r;
            GSlider.Value = g;
            BSlider.Value = b;
            RSlider.ValueChanged += Slider_ValueChanged;
            GSlider.ValueChanged += Slider_ValueChanged;
            BSlider.ValueChanged += Slider_ValueChanged;

            // 窗口加载完成后再更新预览（确保所有控件就绪）
            Loaded += (_, _) =>
            {
                _loaded = true;
                RefreshPreview();
            };
        }

        private void RefreshPreview()
        {
            var r = (byte)RSlider.Value;
            var g = (byte)GSlider.Value;
            var b = (byte)BSlider.Value;

            RValue.Text = r.ToString();
            GValue.Text = g.ToString();
            BValue.Text = b.ToString();
            var hex = $"#{r:X2}{g:X2}{b:X2}";
            HexBox.Text = hex;
            PreviewBox.Background = new SolidColorBrush(Color.FromRgb(r, g, b));
        }

        private void Slider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_loaded) RefreshPreview();
        }

        private void RValue_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!_loaded) return;
            if (byte.TryParse(RValue.Text, out var v)) { RSlider.Value = v; RefreshPreview(); }
        }

        private void GValue_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!_loaded) return;
            if (byte.TryParse(GValue.Text, out var v)) { GSlider.Value = v; RefreshPreview(); }
        }

        private void BValue_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!_loaded) return;
            if (byte.TryParse(BValue.Text, out var v)) { BSlider.Value = v; RefreshPreview(); }
        }

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            SelectedColor = HexBox.Text.Trim();
            DialogResult = true;
            Close();
        }
    }
}
