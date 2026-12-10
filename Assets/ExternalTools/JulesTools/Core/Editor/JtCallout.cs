using UnityEngine.UIElements;

namespace JulesTools.Core
{
    public enum JtMessageKind
    {
        None,
        Info,
        Success,
        Warning,
        Error
    }

    /// <summary>
    /// A message: a coloured 2 px line on the left, an icon, the text in the normal colour.
    /// Errors use carmine, never the brand red.
    /// </summary>
    public class JtCallout : VisualElement
    {
        public const string UssClassName = "jt-callout";

        private readonly JtIcon _icon;
        private readonly Label _text;
        private JtMessageKind _kind = JtMessageKind.None;

        public JtCallout() : this(JtMessageKind.Info, string.Empty)
        {
        }

        public JtCallout(JtMessageKind kind, string text)
        {
            AddToClassList(UssClassName);

            _icon = new JtIcon();
            _icon.AddToClassList("jt-callout__icon");
            Add(_icon);

            _text = new Label();
            _text.AddToClassList("jt-callout__text");
            Add(_text);

            Kind = kind;
            Text = text;
        }

        public string Text
        {
            get => _text.text;
            set => _text.text = value ?? string.Empty;
        }

        /// <summary>None reads as Info.</summary>
        public JtMessageKind Kind
        {
            get => _kind;
            set
            {
                if (_kind != JtMessageKind.None)
                    RemoveFromClassList(ModifierClass(_kind));

                _kind = value == JtMessageKind.None ? JtMessageKind.Info : value;
                AddToClassList(ModifierClass(_kind));
                _icon.Kind = IconFor(_kind);
                _icon.MarkDirtyRepaint();
            }
        }

        public static JtIconKind IconFor(JtMessageKind kind)
        {
            switch (kind)
            {
                case JtMessageKind.Success: return JtIconKind.Check;
                case JtMessageKind.Warning: return JtIconKind.Warning;
                case JtMessageKind.Error: return JtIconKind.Error;
                default: return JtIconKind.Info;
            }
        }

        internal static string ModifierClass(JtMessageKind kind)
        {
            return UssClassName + "--" + kind.ToString().ToLowerInvariant();
        }
    }
}
