using System;
using UnityEngine.UIElements;

namespace JulesTools.Core
{
    /// <summary>The bar at the bottom of a window: a status line, then the actions, the primary one last.</summary>
    public class JtFooter : VisualElement
    {
        public const string UssClassName = "jt-footer";

        private readonly VisualElement _status;
        private readonly JtIcon _statusIcon;
        private readonly Label _statusText;
        private JtMessageKind _statusKind = JtMessageKind.None;

        public JtFooter()
        {
            AddToClassList(UssClassName);

            _status = new VisualElement();
            _status.AddToClassList("jt-footer__status");
            Add(_status);

            _statusIcon = new JtIcon();
            _statusIcon.AddToClassList("jt-footer__status-icon");
            _status.Add(_statusIcon);

            _statusText = new Label("Ready.");
            _statusText.AddToClassList("jt-footer__status-text");
            _status.Add(_statusText);

            Actions = new VisualElement();
            Actions.AddToClassList("jt-footer__actions");
            Add(Actions);
        }

        public VisualElement Actions { get; }

        public string StatusText => _statusText.text;

        public JtMessageKind StatusKind => _statusKind;

        /// <summary>With a kind other than None, an icon of that kind leads the text.</summary>
        public void SetStatus(string text, JtMessageKind kind = JtMessageKind.None)
        {
            _statusText.text = string.IsNullOrEmpty(text) ? "Ready." : text;
            _statusText.tooltip = _statusText.text;

            if (_statusKind != JtMessageKind.None)
                _status.RemoveFromClassList(StatusModifierClass(_statusKind));

            _statusKind = kind;
            if (kind != JtMessageKind.None)
            {
                _status.AddToClassList(StatusModifierClass(kind));
                _statusIcon.Kind = JtCallout.IconFor(kind);
                _statusIcon.MarkDirtyRepaint();
            }
        }

        public Button AddButton(string text, Action clicked)
        {
            var button = JtUI.Button(text, clicked);
            Actions.Add(button);
            return button;
        }

        /// <summary>The one red action of the window.</summary>
        public JtPrimaryButton AddPrimaryButton(string text, Action clicked)
        {
            var button = new JtPrimaryButton(text, clicked);
            Actions.Add(button);
            return button;
        }

        internal static string StatusModifierClass(JtMessageKind kind)
        {
            return "jt-footer__status--" + kind.ToString().ToLowerInvariant();
        }
    }
}
