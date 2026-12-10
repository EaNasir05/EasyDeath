using UnityEngine.UIElements;

namespace JulesTools.Core
{
    /// <summary>
    /// The ink band at the top of every JulesTools window: the tool's mark, the tool name in Anton, and the
    /// publisher on the right, a red square then "JULESTOOLS · Vx.y.z". Identical in both Editor themes.
    /// Without a mark (a tool not given one yet), the JulesTools cross takes its place.
    /// </summary>
    public class JtHeader : VisualElement
    {
        public const string UssClassName = "jt-header";

        private readonly JtSymbol _symbol;
        private readonly JtMark _mark;
        private readonly Label _title;
        private readonly Label _meta;
        private string _toolName = string.Empty;
        private string _version = string.Empty;

        public JtHeader(string toolName, string version) : this(toolName, version, null)
        {
        }

        public JtHeader(string toolName, string version, JtToolMark mark)
        {
            AddToClassList(UssClassName);

            _symbol = new JtSymbol();
            _symbol.AddToClassList("jt-header__symbol");
            Add(_symbol);

            _mark = new JtMark();
            _mark.AddToClassList("jt-header__mark");
            Add(_mark);

            _title = new Label();
            _title.AddToClassList("jt-header__title");
            var anton = JtTheme.AntonFont;
            if (anton != null)
                _title.style.unityFontDefinition = new StyleFontDefinition(FontDefinition.FromFont(anton));
            Add(_title);

            var spacer = new VisualElement();
            spacer.AddToClassList("jt-header__spacer");
            Add(spacer);

            var tag = new VisualElement { pickingMode = PickingMode.Ignore };
            tag.AddToClassList("jt-header__tag");
            Add(tag);

            _meta = new Label();
            _meta.AddToClassList("jt-header__meta");
            Add(_meta);

            ToolName = toolName;
            Version = version;
            Mark = mark;
        }

        /// <summary>Shown in capitals: Anton is only ever set in uppercase.</summary>
        public string ToolName
        {
            get => _toolName;
            set
            {
                _toolName = value ?? string.Empty;
                _title.text = _toolName.ToUpperInvariant();
            }
        }

        public string Version
        {
            get => _version;
            set
            {
                _version = value ?? string.Empty;
                _meta.text = _version.Length == 0 ? "JULESTOOLS" : $"JULESTOOLS · V{_version.ToUpperInvariant()}";
            }
        }

        /// <summary>The tool's own mark; null shows the JulesTools cross.</summary>
        public JtToolMark Mark
        {
            get => _mark.ToolMark;
            set
            {
                _mark.ToolMark = value;
                _mark.style.display = value != null ? DisplayStyle.Flex : DisplayStyle.None;
                _symbol.style.display = value != null ? DisplayStyle.None : DisplayStyle.Flex;
            }
        }
    }
}
