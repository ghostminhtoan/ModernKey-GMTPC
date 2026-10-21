using System;
using System.Collections.Generic;

namespace ModernKey.Core
{
    /// <summary>
    /// Bộ từ điển tiếng Anh thông dụng (IT, Gaming, Văn phòng, Lập trình) để bảo vệ từ không bị ép dấu tiếng Việt.
    /// </summary>
    public static class EnglishDictionary
    {
        private static readonly HashSet<string> CommonWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            // Từ vựng IT & Lập trình (Chỉ giữ từ an toàn, không xung đột với tiếng Việt)
            "admin", "ajax", "apex", "auth", "auto", "back", "base", "best", "bind", "bits", "blue", "bold", "boot",
            "branch", "break", "byte", "call", "card", "case", "cast", "chat", "chew", "clear", "client", "code",
            "commit", "complex", "core", "cortex", "cost", "costs", "crew", "crop", "cyan", "dark", "data", "date",
            "desk", "diff", "disk", "drag", "drew", "drop", "dropbox", "dump", "duplex", "dust", "dwarf", "east",
            "edge", "edit", "exec", "fade", "false", "fast", "fax", "feed", "fetch", "file", "fill", "find",
            "firefox", "fix", "flew", "flex", "font", "form", "fox", "free", "game", "glow", "gold", "gray",
            "grep", "grew", "grid", "guest", "hash", "help", "hide", "home", "hook", "host", "hosts", "icon",
            "index", "info", "init", "interview", "interviews", "item", "just", "kill", "knew", "last", "latex",
            "like", "line", "link", "linux", "list", "lists", "load", "lock", "loop", "lost", "make", "mask",
            "matrix", "menu", "merge", "mode", "most", "move", "multiplex", "must", "name", "neon", "netflix",
            "new", "news", "next", "node", "null", "open", "pack", "page", "pass", "past", "paste", "patch",
            "peer", "pick", "ping", "pink", "pipe", "pixel", "pixels", "play", "pong", "pool", "port", "post",
            "posts", "prefix", "prev", "proxy", "pull", "push", "qwen", "qwerty", "read", "redo", "regex",
            "relax", "remix", "reset", "response", "responses", "responsive", "review", "reviews", "risk", "root",
            "rule", "save", "scale", "scan", "screw", "seed", "seek", "send", "server", "show", "simplex",
            "simpletelex", "site", "size", "sock", "sort", "span", "stage", "status", "stew", "stop", "suffix",
            "sweet", "swift", "switch", "sync", "take", "tall", "task", "team", "tele", "telex", "test", "tests",
            "text", "thin", "time", "token", "true", "trust", "tweet", "twenty", "twin", "two", "type", "undo",
            "unit", "unix", "user", "vertex", "view", "views", "wait", "west", "wide", "word", "work", "wrap", "zoom",

            // Từ vựng tiếng Anh thông dụng hay bị dính dấu oan
            "about", "after", "again", "almost", "along", "also", "always", "among", "animal",
            "another", "answer", "around", "became", "become", "before", "behind", "being",
            "below", "between", "black", "board", "change", "check", "close", "color", "come",
            "could", "course", "cover", "cross", "direct", "draw", "early", "earth", "enough",
            "every", "example", "family", "feel", "feet", "fire", "first", "fish",
            "food", "found", "four", "friend", "from", "front", "give", "given",
            "good", "great", "green", "ground", "group", "grow", "half", "hand", "hard",
            "have", "head", "hear", "heard", "here", "high", "hold", "house",
            "keep", "kind", "know", "land", "large", "later", "learn", "leave",
            "left", "life", "light", "live", "look", "made", "many",
            "mean", "might", "mile", "miss", "more", "much",
            "near", "need", "never", "night", "number", "often", "once",
            "only", "order", "other", "part", "people", "picture", "place", "plant",
            "point", "press", "problem", "public", "question", "real", "right", "river", "room", "round",
            "same", "school", "second", "seem", "sentence", "side", "small", "some", "sound",
            "spell", "stand", "start", "state", "still", "story", "study", "such", "system",
            "talk", "tell", "than", "that", "them", "then", "there", "these", "they",
            "thing", "think", "those", "thought", "three", "through",
            "together", "took", "tree", "turn", "under", "until", "walk", "want", "watch",
            "water", "well", "went", "were", "what", "when", "where", "which", "while",
            "white", "whole", "will", "with", "without", "world", "would",
            "write", "year", "young"
        };

        private static readonly HashSet<string> CustomWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly object _customWordsLock = new object();

        public static int CustomWordCount
        {
            get
            {
                lock (_customWordsLock)
                {
                    return CustomWords.Count;
                }
            }
        }

        public static void ClearCustomWords()
        {
            lock (_customWordsLock)
            {
                CustomWords.Clear();
            }
        }

        public static void AddCustomWord(string word)
        {
            if (string.IsNullOrWhiteSpace(word)) return;
            lock (_customWordsLock)
            {
                CustomWords.Add(word.Trim());
            }
        }

        public static void SetCustomWords(IEnumerable<string> words)
        {
            lock (_customWordsLock)
            {
                CustomWords.Clear();
                if (words != null)
                {
                    foreach (var w in words)
                    {
                        if (!string.IsNullOrWhiteSpace(w))
                        {
                            CustomWords.Add(w.Trim());
                        }
                    }
                }
            }
        }

        public static bool IsCommonEnglishWord(string word)
        {
            if (string.IsNullOrEmpty(word)) return false;
            if (CommonWords.Contains(word)) return true;
            lock (_customWordsLock)
            {
                return CustomWords.Contains(word);
            }
        }
    }
}