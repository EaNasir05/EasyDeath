using UnityEngine.UIElements;

namespace JulesTools.Core
{
    /// <summary>The pictograms of the charte graphique v1.0.</summary>
    public enum JtIconKind
    {
        Folder,
        Settings,
        Search,
        Error,
        Info,
        Check,
        Close,
        External,
        Play,
        Warning,
        Add,
        Download
    }

    /// <summary>A charte pictogram, drawn as vectors in the element's text colour (USS <c>color</c>).</summary>
    public class JtIcon : VisualElement
    {
        public const string UssClassName = "jt-icon";

        private JtIconKind _kind;

        public JtIcon() : this(JtIconKind.Info)
        {
        }

        public JtIcon(JtIconKind kind)
        {
            _kind = kind;
            AddToClassList(UssClassName);
            pickingMode = PickingMode.Ignore;
            generateVisualContent += OnGenerateVisualContent;
        }

        public JtIconKind Kind
        {
            get => _kind;
            set
            {
                if (_kind == value)
                    return;

                _kind = value;
                MarkDirtyRepaint();
            }
        }

        private void OnGenerateVisualContent(MeshGenerationContext context)
        {
            JtVector.Draw(context.painter2D, JtVector.Icon(_kind), contentRect, JtVector.IconViewBox, resolvedStyle.color);
        }
    }

    /// <summary>The JulesTools symbol, drawn as vectors in the element's text colour (USS <c>color</c>).</summary>
    public class JtSymbol : VisualElement
    {
        public const string UssClassName = "jt-symbol";

        private bool _simplified;

        public JtSymbol() : this(false)
        {
        }

        /// <param name="simplified">The cross alone, without the arrows: for sizes under 16 px.</param>
        public JtSymbol(bool simplified)
        {
            _simplified = simplified;
            AddToClassList(UssClassName);
            pickingMode = PickingMode.Ignore;
            generateVisualContent += OnGenerateVisualContent;
        }

        public bool Simplified
        {
            get => _simplified;
            set
            {
                if (_simplified == value)
                    return;

                _simplified = value;
                MarkDirtyRepaint();
            }
        }

        private void OnGenerateVisualContent(MeshGenerationContext context)
        {
            var shapes = _simplified ? JtVector.SimplifiedSymbol : JtVector.Symbol;
            JtVector.Draw(context.painter2D, shapes, contentRect, JtVector.SymbolViewBox, resolvedStyle.color);
        }
    }
}
