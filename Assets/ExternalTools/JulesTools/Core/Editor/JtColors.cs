using UnityEngine;

namespace JulesTools.Core
{
    /// <summary>
    /// Brand colours for code that draws by hand (Painter2D, IMGUI). UI Toolkit styles should use
    /// the --jt-* variables of JulesTools.uss instead. Values from the charte graphique v1.0.
    /// </summary>
    public static class JtColors
    {
        public static readonly Color Ink = Hex(0x121212);
        public static readonly Color Paper = Hex(0xF2EFE6);
        public static readonly Color Red = Hex(0xC8321F);
        public static readonly Color RedBright = Hex(0xE8563F);

        public static Color Header => Ink;
        public static Color OnHeader => Paper;
        public static Color Accent => Red;
        public static Color OnAccent => Paper;

        /// <summary>Strokes, pictograms and focus: the brand red falls to 2.2:1 on the dark Editor grey.</summary>
        public static Color AccentGraphic => JtTheme.IsDark ? RedBright : Red;

        public static Color Focus => AccentGraphic;
        public static Color Success => JtTheme.IsDark ? Hex(0x5CC48A) : Hex(0x17603C);
        public static Color Warning => JtTheme.IsDark ? Hex(0xF2C230) : Hex(0x6B4700);
        public static Color Error => JtTheme.IsDark ? Hex(0xFF7A93) : Hex(0xA3123C);
        public static Color Info => JtTheme.IsDark ? Hex(0x8AB0F7) : Hex(0x1F4FA8);
        public static Color TextSecondary => JtTheme.IsDark ? Hex(0x9A9A9A) : Hex(0x4D4D4D);

        public static Color ForMessage(JtMessageKind kind)
        {
            switch (kind)
            {
                case JtMessageKind.Success: return Success;
                case JtMessageKind.Warning: return Warning;
                case JtMessageKind.Error: return Error;
                default: return Info;
            }
        }

        private static Color Hex(uint rgb)
        {
            return new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 0xFF);
        }
    }
}
