using System;
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace JulesTools.Core
{
    /// <summary>A row of tabs under the header. The active tab carries a 2 px accent line.</summary>
    public class JtTabBar : VisualElement
    {
        public const string UssClassName = "jt-tabbar";
        public const string TabUssClassName = "jt-tab";
        public const string ActiveTabUssClassName = "jt-tab--active";

        private readonly VisualElement _tabContainer;
        private readonly List<Button> _tabs = new();
        private int _selectedIndex = -1;

        /// <summary>Raised when the user picks another tab, with its index.</summary>
        public event Action<int> SelectionChanged;

        public JtTabBar(params string[] labels)
        {
            AddToClassList(UssClassName);

            _tabContainer = new VisualElement();
            _tabContainer.AddToClassList("jt-tabbar__tabs");
            Add(_tabContainer);

            Trailing = new VisualElement();
            Trailing.AddToClassList("jt-tabbar__trailing");
            Add(Trailing);

            if (labels != null)
            {
                foreach (string label in labels)
                    AddTab(label);
            }

            if (_tabs.Count > 0)
                SetSelectedIndexWithoutNotify(0);
        }

        /// <summary>Right-aligned slot for a filter field or a secondary action.</summary>
        public VisualElement Trailing { get; }

        public int TabCount => _tabs.Count;

        public int SelectedIndex
        {
            get => _selectedIndex;
            set
            {
                if (value == _selectedIndex)
                    return;

                SetSelectedIndexWithoutNotify(value);
                SelectionChanged?.Invoke(_selectedIndex);
            }
        }

        public Button AddTab(string label)
        {
            int index = _tabs.Count;
            var tab = new Button(() => SelectedIndex = index) { text = label, focusable = false };
            tab.AddToClassList(TabUssClassName);
            _tabContainer.Add(tab);
            _tabs.Add(tab);
            return tab;
        }

        public void SetSelectedIndexWithoutNotify(int index)
        {
            if (index < 0 || index >= _tabs.Count)
                throw new ArgumentOutOfRangeException(nameof(index), index, $"The bar has {_tabs.Count} tab(s).");

            _selectedIndex = index;
            for (int tab = 0; tab < _tabs.Count; tab++)
                _tabs[tab].EnableInClassList(ActiveTabUssClassName, tab == index);
        }
    }
}
