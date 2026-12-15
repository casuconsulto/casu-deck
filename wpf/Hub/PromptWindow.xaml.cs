using System;
using System.Windows;
using System.Windows.Input;
using LaplayaWpf.Services;

namespace LaplayaWpf.Hub
{
    // freeform prompt element (oz dec 15 2026 ~17:01 cst):
    // win+space opens it, type anything, ctrl+enter
    // dispatches. interim dispatch target is the local
    // prompt outbox jsonl beside the ini; the routed
    // dispatch lane (agent/bidipoqo, palette freeform
    // fallback) is planned in docs/hub.md. the element is
    // deliberately just a field + dispatch coupling -- the
    // manifest model's smallest surface.
    public partial class PromptWindow : Window
    {
        private readonly Action<string> _dispatch;

        public PromptWindow(Action<string> dispatch)
        {
            InitializeComponent();
            _dispatch = dispatch;
            WindowDrag.Attach(this);
            Header.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ButtonState == MouseButtonState.Pressed) DragMove();
            };
            PromptBox.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter &&
                    (Keyboard.Modifiers & ModifierKeys.Control) != 0)
                {
                    e.Handled = true;
                    Dispatch();
                }
                else if (e.Key == Key.Escape)
                {
                    e.Handled = true;
                    Close();
                }
            };
            Loaded += (_, _) => PromptBox.Focus();
        }

        private void Dispatch()
        {
            var text = PromptBox.Text.Trim();
            if (text == "") return;
            _dispatch(text);
            Close();
        }

        private void DispatchBtn_Click(object sender, RoutedEventArgs e) =>
            Dispatch();

        private void CloseBtn_Click(object sender, RoutedEventArgs e) =>
            Close();
    }
}
