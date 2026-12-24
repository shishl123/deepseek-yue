using System;
using System.Text;

namespace DshPet
{
    /// <summary>
    /// 展示层乱码修复：部分上游字段是「UTF-8 字节被按 Latin-1 解码」的双重编码
    /// （例如昵称 莫扎特 → è«æ­ä¹、401 错误文案）。只在显示边界调用，原始字符串不改。
    /// 仅在整串字符都落在 Latin-1 区、重新按 UTF-8 严格解码成功且结果含 CJK 时才采用。
    /// </summary>
    public static class TextRepair
    {
        public static string Display(string s)
        {
            string fixedText;
            if (TryRepair(s, out fixedText)) return fixedText;
            return s ?? "";
        }

        public static bool TryRepair(string s, out string fixedText)
        {
            fixedText = null;
            if (string.IsNullOrEmpty(s)) return false;
            bool high = false;
            byte[] bytes = new byte[s.Length];
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\uFFFD' || c > '\u00FF') return false;
                if (c >= '\u0080') high = true;
                bytes[i] = (byte)c;
            }
            if (!high) return false;

            string decoded;
            try
            {
                UTF8Encoding strict = new UTF8Encoding(false, true);
                decoded = strict.GetString(bytes);
            }
            catch
            {
                return false;
            }
            if (string.IsNullOrEmpty(decoded)) return false;
            if (!HasCjk(decoded)) return false;
            fixedText = decoded;
            return true;
        }

        static bool HasCjk(string s)
        {
            foreach (char c in s)
            {
                if (c >= '\u4E00' && c <= '\u9FFF') return true;
                if (c >= '\u3400' && c <= '\u4DBF') return true;
                if (c >= '\u3000' && c <= '\u303F') return true;
                if (c >= '\uFF00' && c <= '\uFFEF') return true;
            }
            return false;
        }
    }
}
