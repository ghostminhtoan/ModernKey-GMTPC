using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using ModernKey.Config;
using ModernKey.Models;

namespace ModernKey.Core
{
    public class VietnameseEngine
    {
        [DllImport("user32.dll")]
        private static extern short GetKeyState(int nVirtKey);

        private static bool _hookReportedCaps = false;

        public static bool IsCapsLockActive()
        {
            return _hookReportedCaps;
        }

        private readonly AppSettings _settings;
        private readonly MacroManager _macroManager;

        // Buffer lưu trữ các phím gốc đã gõ cho từ hiện tại
        private readonly List<char> _charBuffer = new List<char>();

        // Buffer lưu trữ các phím cho gõ tắt (Macro) chuẩn OpenKey C++: hỗ trợ cả chữ cái, chữ số (1111, 023), ký hiệu (///, ??)
        private readonly List<char> _macroBuffer = new List<char>();

        // Cờ trạng thái
        private bool _inNumberSequence = false;
        private int _upperCaseSentenceStatus = 2; // 0: binh thuong, 1: vua gap dau cham/hoi/than, 2: dau cau (khoi tao mac dinh la 2 de viet hoa tu dau tien)
        private bool _isFirstWordOfSentence = false;
        private bool _isRawWordOnScreen = false;
        private string _lastCommittedWord = string.Empty;
        private bool _justCommittedSpace = false;
        private readonly StringBuilder _mathBuffer = new StringBuilder();

        private static bool IsMathChar(char c)
        {
            return (c >= '0' && c <= '9') || c == '+' || c == '-' || c == '*' || c == '/' || c == '^' || c == '%' || c == '(' || c == ')' || c == '.' || c == ',';
        }

        public VietnameseEngine(AppSettings settings, MacroManager macroManager)
        {
            _settings = settings ?? new AppSettings();
            _macroManager = macroManager ?? new MacroManager();
        }

        public void Reset(bool clearLastWord = false, bool resetSentence = false)
        {
            _charBuffer.Clear();
            _macroBuffer.Clear();
            _mathBuffer.Clear();
            _inNumberSequence = false;
            _isFirstWordOfSentence = false;
            if (resetSentence)
            {
                _upperCaseSentenceStatus = 0;
            }
            _isRawWordOnScreen = false;
            if (clearLastWord)
            {
                _lastCommittedWord = string.Empty;
                _justCommittedSpace = false;
            }
        }

        public void Reset()
        {
            Reset(false, false);
        }

        public void ResetSentenceStatus()
        {
            _upperCaseSentenceStatus = 0;
            _isFirstWordOfSentence = false;
        }

        public void SetSentenceStart()
        {
            _upperCaseSentenceStatus = 2;
            _isFirstWordOfSentence = false;
        }

        public bool HasPendingWord => _charBuffer.Count > 0;

        public string GetCurrentBufferWord()
        {
            if (_charBuffer != null && _charBuffer.Count > 0)
            {
                return new string(_charBuffer.ToArray());
            }
            if (_macroBuffer != null && _macroBuffer.Count > 0)
            {
                return new string(_macroBuffer.ToArray());
            }
            return string.Empty;
        }

        private static bool IsSymbolOnly(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            foreach (char c in text)
            {
                if (char.IsLetterOrDigit(c) || char.IsWhiteSpace(c))
                    return false;
            }
            return true;
        }

        private bool TryFindMacroMatch(string text, out string matchedShortcut, out string replacement)
        {
            matchedShortcut = null;
            replacement = null;
            if (string.IsNullOrEmpty(text)) return false;

            // Khớp chính xác toàn bộ chuỗi text với từ viết tắt đã đăng ký (Full Word Exact Match)
            // Tuyệt đối không quét suffix bên trong từ chữ cái để tránh lỗi gõ app -> apeople (pp) hay ctrl -> ctrả lời (trl)
            if (_macroManager.TryGetMacro(text, _settings.AutoCapsMacro, out replacement))
            {
                matchedShortcut = text;
                return true;
            }

            return false;
        }

        private static readonly HashSet<string> _codeKeywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "const", "return", "class", "public", "private", "protected", "function", "static",
            "import", "export", "var", "let", "while", "yield", "async", "await", "struct",
            "interface", "namespace", "using", "case", "default", "false", "true", "null",
            "undefined", "string", "double", "float", "boolean", "package", "switch", "typeof"
        };

        private static bool IsCodeOrUrlPattern(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            string lower = text.ToLowerInvariant();
            if (lower.StartsWith("http:") || lower.StartsWith("https:") || lower.StartsWith("git ") || lower.StartsWith("www.") || lower.StartsWith("//"))
                return true;
            return false;
        }

        private static bool IsCodeKeyword(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            return _codeKeywords.Contains(text);
        }

        private static bool HasMainVowel(string word)
        {
            if (string.IsNullOrEmpty(word)) return false;
            if (word.Length == 2 && (word.Equals("gi", StringComparison.OrdinalIgnoreCase) || word.Equals("qu", StringComparison.OrdinalIgnoreCase)))
                return false;
            return HasAnyVowel(word);
        }

        private static bool IsTbtTogglePair(char key1, char key2)
        {
            if (key1 == '\0' || key2 == '\0') return false;
            if (key1 == key2) return true;
            if ((key1 == '6' && key2 == '^') || (key1 == '^' && key2 == '6')) return true;
            if ((key1 == '7' && key2 == '&') || (key1 == '&' && key2 == '7')) return true;
            if ((key1 == '8' && key2 == '*') || (key1 == '*' && key2 == '8')) return true;
            if ((key1 == '[' && key2 == '{') || (key1 == '{' && key2 == '[')) return true;
            if ((key1 == ']' && key2 == '}') || (key1 == '}' && key2 == ']')) return true;
            return false;
        }

        private bool IsTuBinhTranPunctuation(char ch)
        {
            if (ch == ')')
                return true;

            if (ch != '[' && ch != ']' && ch != '^' && ch != '&' && ch != '*' && ch != '(' && ch != '{' && ch != '}')
                return false;

            // Nếu đang trong chuỗi số (vd: 2*83, 15^2): các ký hiệu này là toán tử số học
            if (_inNumberSequence)
                return true;

            if (_charBuffer.Count == 0)
                return false;

            char lastKey = _charBuffer[_charBuffer.Count - 1];

            // Nếu gõ lặp lại cùng phím hoặc phím Shift tương ứng:
            // (66/^^, 77/&&, 88/**, 99/((, [[/{{, ]]/}})
            // Đây là phím toggle phục hồi ký tự gốc chuẩn OpenKey C++, không phải dấu câu ngắt từ
            if (IsTbtTogglePair(lastKey, ch))
                return false;

            string currentDisplay = GetDisplayWord(_charBuffer);
            if (string.IsNullOrEmpty(currentDisplay))
                return false;

            char lastChar = currentDisplay[currentDisplay.Length - 1];
            char lastLower = char.ToLower(lastChar);

            // Nếu từ đã có nguyên âm chính và kết thúc bằng phụ âm (như "Tốt", "cân", "trên", "ôm", "uống")
            if (HasMainVowel(currentDisplay) && IsConsonant(lastChar))
            {
                return true;
            }

            // Nếu từ đã có nguyên âm chính nhưng ký tự cuối không thể kết hợp với ký hiệu này để tạo nguyên âm đôi hợp lệ
            if (HasMainVowel(currentDisplay))
            {
                if ((ch == '^' || ch == '6') && !(lastLower == 'a' || lastLower == 'u')) return true;
                if ((ch == '&' || ch == '7') && !(lastLower == 'e' || lastLower == 'i' || lastLower == 'y' || lastLower == 'u')) return true;
                if ((ch == '*' || ch == '8') && !(lastLower == 'o' || lastLower == 'u')) return true;
                if ((ch == '[' || ch == '{') && !(lastLower == 'u' || lastLower == 'ơ')) return true;
                if ((ch == ']' || ch == '}') && !(lastLower == 'u' || lastLower == 'o' || lastLower == 'ư')) return true;
                if ((ch == '(' || ch == '9') && !(lastLower == 'a' || lastLower == 'o' || lastLower == 'u')) return true;
            }

            return false;
        }

        public bool HandleEscUndo(out int backspaceCount, out string newString)
        {
            backspaceCount = 0;
            newString = null;
            if (_settings.EscKeyUndo && _charBuffer.Count > 0)
            {
                string displayWord = GetDisplayWord(_charBuffer);
                string rawWord = new string(_charBuffer.ToArray());
                if (!string.IsNullOrEmpty(displayWord) && displayWord != rawWord)
                {
                    backspaceCount = displayWord.Length;
                    newString = rawWord;
                    Reset();
                    return true;
                }
            }
            Reset();
            return false;
        }

        public bool ProcessKey(char ch, int vkCode, bool isShift, bool isCaps, bool isCtrl, bool isAlt,
                               out int backspaceCount, out string newString)
        {
            return ProcessKey(ch, vkCode, isShift, isCaps, isCtrl, isAlt, out backspaceCount, out newString, out _);
        }

        public bool ProcessKey(char ch, int vkCode, bool isShift, bool isCaps, bool isCtrl, bool isAlt,
                               out int backspaceCount, out string newString, out int trailingVkCode)
        {
            _hookReportedCaps = isCaps;
            backspaceCount = 0;
            newString = null;
            trailingVkCode = 0;

            // Đảm bảo casing của ch phản ánh đúng phím Shift hoặc CapsLock khi gõ chữ cái
            if (char.IsLetter(ch))
            {
                bool targetUpper = isShift ^ isCaps;
                ch = targetUpper ? char.ToUpper(ch) : char.ToLower(ch);
            }

            // Ghi nhận thống kê trên luồng nền (ThreadPool) để không gây giật/lag luồng bàn phím
            bool isCurrentVietnamese = _settings.IsVietnamese;
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    TypingStatsManager.Instance.RecordKeystroke(isWordBreak: false, isVietnamese: isCurrentVietnamese);
                }
                catch { }
            });

            // 0. Phím ESC: hoàn tác từ tiếng Việt về ký tự gốc nếu bật EscKeyUndo, hoặc reset engine
            if (vkCode == 0x1B)
            {
                if (HandleEscUndo(out backspaceCount, out newString))
                {
                    return true;
                }
                return false;
            }

            // 1. Nếu đang giữ phím điều khiển (Ctrl hoặc Alt hoặc Win)
            if (isCtrl || isAlt)
            {
                Reset();
                return false;
            }

            // 2. Nếu chế độ Tiếng Anh: kiểm tra tính biểu thức số học hoặc gõ tắt tiếng Anh
            if (!_settings.IsVietnamese)
            {
                if (_settings.InlineMathEvaluator)
                {
                    if (vkCode == 0x08)
                    {
                        if (_mathBuffer.Length > 0) _mathBuffer.Remove(_mathBuffer.Length - 1, 1);
                    }
                    else if (ch == '=')
                    {
                        string mathCandidate = _mathBuffer.ToString();
                        if (MathEvaluator.IsPotentialMathExpression(mathCandidate + "=", out string mathExpr) &&
                            MathEvaluator.TryEvaluate(mathExpr, out double mRes, out string mFormatted))
                        {
                            newString = "=" + mFormatted;
                            backspaceCount = 0;
                            _mathBuffer.Clear();
                            Reset();
                            return true;
                        }
                    }
                    else if (IsMathChar(ch))
                    {
                        if (_mathBuffer.Length < 64) _mathBuffer.Append(ch);
                    }
                    else if (!char.IsWhiteSpace(ch) || _mathBuffer.Length == 0)
                    {
                        _mathBuffer.Clear();
                    }
                }

                if (_settings.UseMacro && _settings.UseMacroInEnglish)
                {
                    return ProcessEnglishMacroOnly(ch, vkCode, out backspaceCount, out newString, out trailingVkCode);
                }
                return false;
            }

            // Nếu phím gõ không phải Backspace hay Space thì hủy cờ vừa ngắt từ bằng space
            if (vkCode != 0x08 && vkCode != 0x20 && ch != ' ')
            {
                _justCommittedSpace = false;
            }

            // 3. Phím Backspace
            if (vkCode == 0x08)
            {
                _isRawWordOnScreen = false;
                if (_macroBuffer.Count > 0) _macroBuffer.RemoveAt(_macroBuffer.Count - 1);
                if (_mathBuffer.Length > 0) _mathBuffer.Remove(_mathBuffer.Length - 1, 1);

                // Khôi phục từ trước nếu vừa bấm Space xong rồi bấm Backspace để đổi dấu
                if (_justCommittedSpace && _charBuffer.Count == 0 && !string.IsNullOrEmpty(_lastCommittedWord))
                {
                    _justCommittedSpace = false;
                    var restored = SynchronizeBufferWithDisplay(_lastCommittedWord, _settings.CurrentInputMethod, _settings.ModernToneRules, _settings.CustomRules);
                    if (restored != null && restored.Count > 0)
                    {
                        _charBuffer.Clear();
                        _charBuffer.AddRange(restored);
                    }
                    return false; // Windows sẽ tự xóa ký tự space vừa gõ
                }
                _justCommittedSpace = false;

                if (_charBuffer.Count == 1 && _isFirstWordOfSentence)
                {
                    _isFirstWordOfSentence = false;
                    if (_settings.UpperCaseFirstChar)
                    {
                        _upperCaseSentenceStatus = 2;
                    }
                }
                else if (_charBuffer.Count == 0 && _upperCaseSentenceStatus == 2)
                {
                    _upperCaseSentenceStatus = 0;
                }

                string currentDisplay = GetDisplayWord(_charBuffer);
                if (string.IsNullOrEmpty(currentDisplay) || currentDisplay.Length <= 1)
                {
                    _charBuffer.Clear();
                }
                else
                {
                    string remainingDisplay = currentDisplay.Substring(0, currentDisplay.Length - 1);
                    var newBuf = SynchronizeBufferWithDisplay(remainingDisplay, _settings.CurrentInputMethod, _settings.ModernToneRules);
                    _charBuffer.Clear();
                    if (newBuf != null && newBuf.Count > 0)
                    {
                        _charBuffer.AddRange(newBuf);
                    }
                }
                return false;
            }

            // 4. Ký tự ngắt từ (Space, Enter, Tab) và Dấu câu / Ký hiệu
            bool isSpace = (vkCode == 0x20 || ch == ' ');
            bool isReturn = (vkCode == 0x0D || ch == '\r' || ch == '\n');
            bool isTab = (vkCode == 0x09 || ch == '\t');

            bool isPunctuation = ch == '.' || ch == ',' || ch == ';' || ch == ':' ||
                                 ch == '!' || ch == '?' ||
                                 ch == '/' || ch == '\\' || ch == '|' ||
                                 ch == '<' || ch == '>' ||
                                 ch == '\"' || ch == '\'' || ch == '`' ||
                                 ch == '-' || ch == '_' || ch == '+' || ch == '=' ||
                                 ch == '~' || ch == '@' || ch == '#' || ch == '$' || ch == '%';

            if (_settings.CurrentInputMethod == InputMethod.Custom)
            {
                bool isCustomKey = false;
                if (_settings.CustomRules != null)
                {
                    for (int r = 0; r < _settings.CustomRules.Count; r++)
                    {
                        if (_settings.CustomRules[r].Key == ch) { isCustomKey = true; break; }
                    }
                }
                if (!isCustomKey && (ch == '[' || ch == ']' || ch == '^' || ch == '&' || ch == '*' || ch == '(' || ch == ')' || ch == '{' || ch == '}'))
                    isPunctuation = true;
            }
            else if (_settings.CurrentInputMethod != InputMethod.TuBinhTran)
            {
                if (ch == '[' || ch == ']' || ch == '^' || ch == '&' || ch == '*' || ch == '(' || ch == ')' || ch == '{' || ch == '}')
                    isPunctuation = true;
            }
            else
            {
                if (ch == ')')
                    isPunctuation = true;
                else if (IsTuBinhTranPunctuation(ch))
                    isPunctuation = true;
            }

            // 4.1. Xử lý khi nhấn Phím ngắt từ: Space, Enter, Tab
            if (isSpace || isReturn || isTab)
            {
                // Ưu tiên kiểm tra Macro trước tiên khi ấn phím ngắt theo MacroTriggerMask (hỗ trợ cả từ thô, từ có số như emohehe4, win10)
                if (_settings.UseMacro)
                {
                    bool triggerAllowed = (isSpace && (_settings.MacroTriggerMask & 0x01) != 0) ||
                                          (isReturn && (_settings.MacroTriggerMask & 0x02) != 0);

                    if (triggerAllowed)
                    {
                        // A. Kiểm tra trong _macroBuffer (hỗ trợ số thuần 1111, 023, ký hiệu ///, ??, và chữ kèm số như emohehe4)
                        if (_macroBuffer.Count > 0)
                        {
                            string macroStr = new string(_macroBuffer.ToArray());
                            if (TryFindMacroMatch(macroStr, out string matchedShortcut, out string replacement))
                            {
                                backspaceCount = Math.Min(matchedShortcut.Length, 64);
                                newString = replacement;
                                trailingVkCode = isSpace ? 0x20 : (isReturn ? 0x0D : 0);
                                Reset();
                                return true;
                            }
                        }

                        // B. Kiểm tra trong _charBuffer (từ tiếng Việt có dấu, ví dụ vn -> việt nam)
                        if (_charBuffer.Count > 0)
                        {
                            string displayWord = GetDisplayWord(_charBuffer);
                            string rawWord = new string(_charBuffer.ToArray());

                            if (_macroManager.TryGetMacro(displayWord, _settings.AutoCapsMacro, out string replacement))
                            {
                                backspaceCount = Math.Min(displayWord.Length, 64);
                                newString = replacement;
                                trailingVkCode = isSpace ? 0x20 : (isReturn ? 0x0D : 0);
                                Reset();
                                return true;
                            }
                            else if (_macroManager.TryGetMacro(rawWord, _settings.AutoCapsMacro, out replacement))
                            {
                                backspaceCount = Math.Min(rawWord.Length, 64);
                                newString = replacement;
                                trailingVkCode = isSpace ? 0x20 : (isReturn ? 0x0D : 0);
                                Reset();
                                return true;
                            }
                        }
                    }
                }

                if (_isRawWordOnScreen)
                {
                    Reset();
                    return false;
                }

                if (_settings.UpperCaseFirstChar)
                {
                    if (isReturn)
                    {
                        _upperCaseSentenceStatus = 2;
                    }
                    else if (isSpace)
                    {
                        if (_upperCaseSentenceStatus == 1)
                        {
                            _upperCaseSentenceStatus = 2;
                        }
                    }
                    else if (!isTab)
                    {
                        _upperCaseSentenceStatus = 0;
                    }
                }

                // Tự sửa lỗi chính tả theo từ điển spelling_correction.txt (chỉ áp dụng cho Telex / Simple Telex khi bấm Space hoặc Enter)
                if ((isSpace || isReturn) && (_settings.CurrentInputMethod == InputMethod.Telex || _settings.CurrentInputMethod == InputMethod.SimpleTelex) && _charBuffer.Count > 0)
                {
                    string displayWord = GetDisplayWord(_charBuffer);
                    if (!string.IsNullOrEmpty(displayWord) && SpellingCorrectionManager.Instance.TryCorrect(displayWord, out string correctedWord))
                    {
                        backspaceCount = displayWord.Length;
                        newString = correctedWord;
                        trailingVkCode = isSpace ? 0x20 : 0x0D;
                        Reset();
                        return true;
                    }
                }

                // Smart Code Passthrough: khôi phục từ khóa code khi ngắt từ
                if (_settings.SmartCodePassthrough && _charBuffer.Count > 0)
                {
                    string displayWord = GetDisplayWord(_charBuffer);
                    string rawWord = new string(_charBuffer.ToArray());

                    if (!string.IsNullOrEmpty(displayWord) && displayWord != rawWord && IsCodeKeyword(rawWord))
                    {
                        backspaceCount = displayWord.Length;
                        newString = rawWord;
                        trailingVkCode = isSpace ? 0x20 : (isReturn ? 0x0D : 0);
                        Reset();
                        return true;
                    }
                }

                // 3. Smart English Bypass: Tự động khôi phục từ tiếng Anh thông dụng khi ngắt từ
                if (_settings.SmartEnglishBypass && _charBuffer.Count > 0)
                {
                    string displayWord = GetDisplayWord(_charBuffer);
                    string rawWord = new string(_charBuffer.ToArray());

                    if (!string.IsNullOrEmpty(displayWord) && displayWord != rawWord && EnglishDictionary.IsCommonEnglishWord(rawWord))
                    {
                        backspaceCount = displayWord.Length;
                        newString = rawWord;
                        trailingVkCode = isSpace ? 0x20 : (isReturn ? 0x0D : 0);
                        Reset();
                        return true;
                    }
                }

                try
                {
                    TypingStatsManager.Instance.RecordKeystroke(isWordBreak: true, isVietnamese: _settings.IsVietnamese);
                }
                catch { }

                // Kiểm tra chính tả theo cơ chế OpenKey C++ và tự động khôi phục nếu từ sai chính tả
                if (_settings.CheckSpelling && _settings.RestoreIfWrongSpelling && _charBuffer.Count > 0 && !_isRawWordOnScreen)
                {
                    string displayWord = GetDisplayWord(_charBuffer);
                    string rawWord = new string(_charBuffer.ToArray());

                    if (!string.IsNullOrEmpty(displayWord) && displayWord != rawWord &&
                        OpenKeySpelling.HasToneMarkOnVowel(displayWord) &&
                        !OpenKeySpelling.IsValidWord(displayWord, forceCheckVowel: true, _settings))
                    {
                        string convertedDisplay = CharsetConverter.FromUnicode(displayWord, _settings.CurrentCharset) ?? displayWord;
                        backspaceCount = convertedDisplay.Length;
                        newString = CharsetConverter.FromUnicode(rawWord, _settings.CurrentCharset) ?? rawWord;
                        trailingVkCode = isSpace ? 0x20 : (isReturn ? 0x0D : 0);
                        Reset();
                        return true;
                    }
                }

                string lastWordOnScreen = GetDisplayWord(_charBuffer);
                if (!string.IsNullOrEmpty(lastWordOnScreen))
                {
                    _lastCommittedWord = lastWordOnScreen;
                    _justCommittedSpace = isSpace;
                }
                else
                {
                    _justCommittedSpace = false;
                }
                Reset(false);
                return false;
            }

            // 4.2. Xử lý khi gõ Dấu câu / Ký hiệu (Punctuation)
            if (isPunctuation)
            {
                if (IsMathChar(ch))
                {
                    if (_mathBuffer.Length < 64) _mathBuffer.Append(ch);
                }
                else if (ch != '=')
                {
                    _mathBuffer.Clear();
                }

                // 12. Inline Math Evaluator: Tự động tính biểu thức toán học khi gõ dấu '=' (vd: 125*45/2=)
                if (_settings.InlineMathEvaluator && ch == '=')
                {
                    string candidate = _mathBuffer.Length > 0 ? _mathBuffer.ToString() : (_macroBuffer.Count > 0 ? new string(_macroBuffer.ToArray()) : (_charBuffer.Count > 0 ? new string(_charBuffer.ToArray()) : ""));
                    if (MathEvaluator.IsPotentialMathExpression(candidate + "=", out string expr) &&
                        MathEvaluator.TryEvaluate(expr, out double res, out string formattedRes))
                    {
                        newString = "=" + formattedRes;
                        backspaceCount = 0;
                        _mathBuffer.Clear();
                        Reset();
                        return true;
                    }
                }

                // 3. Smart English Bypass khi chạm dấu câu
                if (_settings.SmartEnglishBypass && _charBuffer.Count > 0)
                {
                    string displayWord = GetDisplayWord(_charBuffer);
                    string rawWord = new string(_charBuffer.ToArray());
                    if (!string.IsNullOrEmpty(displayWord) && displayWord != rawWord && EnglishDictionary.IsCommonEnglishWord(rawWord))
                    {
                        backspaceCount = displayWord.Length;
                        newString = rawWord + (ch != '\0' ? ch.ToString() : "");
                        trailingVkCode = 0;
                        Reset();
                        return true;
                    }
                }

                // Ưu tiên kiểm tra Macro trước dấu câu (hỗ trợ cả từ thô, từ có số như emohehe4., vn.)
                if (_settings.UseMacro)
                {
                    if (_charBuffer.Count > 0)
                    {
                        string displayWord = GetDisplayWord(_charBuffer);
                        string rawWord = new string(_charBuffer.ToArray());

                        if (_macroManager.TryGetMacro(displayWord, _settings.AutoCapsMacro, out string replacement))
                        {
                            backspaceCount = Math.Min(displayWord.Length, 64);
                            newString = replacement + (ch != '\0' ? ch.ToString() : "");
                            trailingVkCode = 0;
                            Reset();
                            return true;
                        }
                        else if (_macroManager.TryGetMacro(rawWord, _settings.AutoCapsMacro, out replacement))
                        {
                            backspaceCount = Math.Min(rawWord.Length, 64);
                            newString = replacement + (ch != '\0' ? ch.ToString() : "");
                            trailingVkCode = 0;
                            Reset();
                            return true;
                        }
                    }

                    if (_macroBuffer.Count > 0)
                    {
                        string beforeText = new string(_macroBuffer.ToArray());
                        if (TryFindMacroMatch(beforeText, out string matchedShortcut, out string replacement))
                        {
                            backspaceCount = Math.Min(matchedShortcut.Length, 64);
                            newString = replacement + (ch != '\0' ? ch.ToString() : "");
                            trailingVkCode = 0;
                            Reset();
                            return true;
                        }
                    }
                }

                // B. Ký hiệu này có thể là một phần của macro ký hiệu (như "///" -> "∕", "??" -> "¿?", "==>" -> "⇒")
                if (_settings.UseMacro && ch != '\0')
                {
                    if (_macroBuffer.Count < 64) _macroBuffer.Add(ch);
                    string currentMacro = new string(_macroBuffer.ToArray());
                    if (TryFindMacroMatch(currentMacro, out string symShortcut, out string symRep) &&
                        IsSymbolOnly(symShortcut) && symShortcut.Length >= 2)
                    {
                        backspaceCount = symShortcut.Length - 1; // Ký tự cuối (ch) đang được giữ lại, xóa các ký tự trước đã lên màn hình
                        newString = symRep;
                        trailingVkCode = 0;
                        Reset();
                        return true;
                    }
                }

                if (_isRawWordOnScreen)
                {
                    Reset();
                    return false;
                }

                // Smart Code Passthrough & Kiểm tra chính tả cho dấu câu thông thường
                if (_settings.SmartCodePassthrough && _charBuffer.Count > 0)
                {
                    string displayWord = GetDisplayWord(_charBuffer);
                    string rawWord = new string(_charBuffer.ToArray());
                    if (!string.IsNullOrEmpty(displayWord) && displayWord != rawWord && IsCodeKeyword(rawWord))
                    {
                        backspaceCount = displayWord.Length;
                        newString = rawWord + (ch != '\0' ? ch.ToString() : "");
                        trailingVkCode = 0;
                        Reset();
                        return true;
                    }
                }

                if (_settings.CheckSpelling && _settings.RestoreIfWrongSpelling && _charBuffer.Count > 0 && !_isRawWordOnScreen)
                {
                    string displayWord = GetDisplayWord(_charBuffer);
                    string rawWord = new string(_charBuffer.ToArray());
                    if (!string.IsNullOrEmpty(displayWord) && displayWord != rawWord &&
                        OpenKeySpelling.HasToneMarkOnVowel(displayWord) &&
                        !OpenKeySpelling.IsValidWord(displayWord, forceCheckVowel: true, _settings))
                    {
                        string convertedDisplay = CharsetConverter.FromUnicode(displayWord, _settings.CurrentCharset) ?? displayWord;
                        backspaceCount = convertedDisplay.Length;
                        newString = (CharsetConverter.FromUnicode(rawWord, _settings.CurrentCharset) ?? rawWord) + (ch != '\0' ? ch.ToString() : "");
                        trailingVkCode = 0;
                        Reset();
                        return true;
                    }
                }

                // Cập nhật trạng thái viết hoa đầu câu: chỉ sau dấu chấm '.', '!', '?'
                if (_settings.UpperCaseFirstChar)
                {
                    if (ch == '.' || ch == '!' || ch == '?')
                    {
                        _upperCaseSentenceStatus = 1;
                    }
                    else if (ch == '\"' || ch == '\'' || ch == ')' || ch == ']' || ch == '}' || ch == '”' || ch == '’')
                    {
                        // Giữ nguyên trạng thái nếu vừa sau dấu câu kết thúc (ví dụ: ." hoặc !) )
                    }
                    else
                    {
                        _upperCaseSentenceStatus = 0;
                    }
                }

                string lastWordOnScreen = GetDisplayWord(_charBuffer);
                if (!string.IsNullOrEmpty(lastWordOnScreen))
                {
                    _lastCommittedWord = lastWordOnScreen + (ch != '\0' ? ch.ToString() : "");
                }
                else if (ch != '\0')
                {
                    _lastCommittedWord += ch;
                }

                if (ch == '.' || ch == '!' || ch == '?')
                {
                    _lastCommittedWord = string.Empty;
                }

                // Reset buffer tiếng Việt nhưng KHÔNG xóa _macroBuffer nếu đang gõ chuỗi ký hiệu
                _charBuffer.Clear();
                _inNumberSequence = IsMathChar(ch);
                _isFirstWordOfSentence = false;
                return false;
            }

            // 5. Lưu ký tự hợp lệ vào _macroBuffer và _mathBuffer cho các phím số và chữ
            if (!char.IsControl(ch))
            {
                if (_macroBuffer.Count < 64) _macroBuffer.Add(ch);
                if (IsMathChar(ch))
                {
                    if (_mathBuffer.Length < 64) _mathBuffer.Append(ch);
                }
                else if (char.IsLetter(ch))
                {
                    _mathBuffer.Clear();
                }
            }

            // 5. Kiểm tra bảo vệ số thuần và từ chứa số (như hardcode, hentai2read)
            bool isDigit = char.IsDigit(ch);

            if (isDigit)
            {
                if (_settings.CurrentInputMethod == InputMethod.Telex || _settings.CurrentInputMethod == InputMethod.SimpleTelex)
                {
                    // Khi đang gõ Telex/SimpleTelex mà xuất hiện chữ số (VD: 2 trong hentai2read),
                    // đánh dấu _inNumberSequence = true và reset buffer để không ép rule tiếng Việt sau chữ số
                    _inNumberSequence = true;
                    _charBuffer.Clear();
                    return false;
                }
                else if (_settings.CurrentInputMethod == InputMethod.Vni)
                {
                    // Nếu buffer rỗng hoặc đang trong chuỗi số thuần
                    if (_charBuffer.Count == 0 || _inNumberSequence)
                    {
                        _inNumberSequence = true;
                        _charBuffer.Clear();
                        return false;
                    }
                }
                else if (_settings.CurrentInputMethod == InputMethod.TuBinhTran)
                {
                    string currentDisplay = GetDisplayWord(_charBuffer);
                    bool hasVowelInCur = !string.IsNullOrEmpty(currentDisplay) && HasAnyVowel(currentDisplay);

                    // Nếu đang trong chuỗi số thuần hoặc biểu thức số học sau toán tử (VD: 2*83): giữ nguyên là số thuần
                    if (_inNumberSequence)
                    {
                        _charBuffer.Clear();
                        return false;
                    }

                    // Phím 1..5: Dấu thanh trong TBT (sắc, huyền, hỏi, ngã, nặng)
                    if (ch >= '1' && ch <= '5')
                    {
                        if (hasVowelInCur)
                        {
                            // Từ đã có nguyên âm: phím 1..5 LUÔN LUÔN là phím dấu thanh tiếng Việt!
                            _inNumberSequence = false;
                        }
                        else
                        {
                            // Từ chưa có nguyên âm: phím số là số thuần
                            _inNumberSequence = true;
                            _charBuffer.Clear();
                            return false;
                        }
                    }
                    else if (ch == '0')
                    {
                        _inNumberSequence = true;
                        _charBuffer.Clear();
                        return false;
                    }
                    else if (ch >= '6' && ch <= '9')
                    {
                        // Nếu đang trong chuỗi số thuần (_inNumberSequence = true), duy trì chuỗi số thuần (VD: 36, 27, 18, 09)
                        if (_inNumberSequence)
                        {
                            _charBuffer.Clear();
                            return false;
                        }

                        // Phím 6=â, 7=ê, 8=ô, 9=ă
                        // Nếu từ hiện tại đã có nguyên âm và kết thúc bằng phụ âm (như "Tốt", "cân", "trên", "ôm")
                        // thì các phím 6, 7, 8, 9 là số thuần phía sau từ
                        if (hasVowelInCur && IsConsonant(currentDisplay[currentDisplay.Length - 1]))
                        {
                            _inNumberSequence = true;
                            _charBuffer.Clear();
                            return false;
                        }
                        _inNumberSequence = false;
                    }
                }
                else if (_settings.CurrentInputMethod == InputMethod.Custom)
                {
                    bool isCustomDigitRule = false;
                    if (_settings.CustomRules != null)
                    {
                        for (int r = 0; r < _settings.CustomRules.Count; r++)
                        {
                            if (_settings.CustomRules[r].Key == ch) { isCustomDigitRule = true; break; }
                        }
                    }

                    if (!isCustomDigitRule || _inNumberSequence)
                    {
                        _inNumberSequence = true;
                        _charBuffer.Clear();
                        return false;
                    }
                }
            }
            else
            {
                if (char.IsLetter(ch) || ch == '[' || ch == ']')
                {
                    // Nếu trước đó vừa có chữ số (_inNumberSequence = true) như hentai2read ➔ read
                    // Xóa buffer phím trước để không biến đổi tiếng Việt ghép vào từ đằng trước có số
                    if (_inNumberSequence)
                    {
                        _charBuffer.Clear();
                    }
                    _inNumberSequence = false;
                }
            }

            // 5.5. Smart Code Passthrough: nếu chuỗi đang gõ là URL hoặc từ khóa code, không biến đổi tiếng Việt
            if (_settings.SmartCodePassthrough && _charBuffer.Count > 0)
            {
                string rawWord = new string(_charBuffer.ToArray()) + ch;
                if (IsCodeOrUrlPattern(rawWord))
                {
                    _charBuffer.Add(ch);
                    return false;
                }
            }

            // 5.8. Tự động viết hoa chữ cái đầu câu (UpperCaseFirstChar)
            bool wasAutoUpper = false;
            if (_settings.UpperCaseFirstChar && _charBuffer.Count == 0 && !isSpace && !isReturn && !isTab && !isPunctuation)
            {
                if (_upperCaseSentenceStatus == 2)
                {
                    _isFirstWordOfSentence = true;
                    _upperCaseSentenceStatus = 0;
                    if (char.IsLetter(ch))
                    {
                        bool physicallyUpper = isShift ^ isCaps;
                        if (!physicallyUpper)
                        {
                            wasAutoUpper = true;
                        }
                        ch = char.ToUpper(ch);
                        isShift = true;
                    }
                }
                else if (_upperCaseSentenceStatus == 1)
                {
                    _upperCaseSentenceStatus = 0;
                }
            }

            // 6. Xử lý gõ tiếng Việt với cơ chế Delta-Change thông minh
            bool transformed = TryTransformVietnamese(ch, wasAutoUpper, out backspaceCount, out newString);
            if (transformed)
            {
                _mathBuffer.Clear();
            }
            return transformed;
        }

        public bool TryTriggerMacroDirect(out int backspaceCount, out string newString)
        {
            backspaceCount = 0;
            newString = null;
            if (!_settings.UseMacro) return false;

            // 1. Kiểm tra trong _macroBuffer trước (hỗ trợ số thuần 1111, 023, ký hiệu ///, ??, và chữ)
            if (_macroBuffer.Count > 0)
            {
                string macroStr = new string(_macroBuffer.ToArray());
                if (TryFindMacroMatch(macroStr, out string matchedShortcut, out string replacement))
                {
                    backspaceCount = Math.Min(matchedShortcut.Length, 30);
                    newString = replacement;
                    Reset();
                    return true;
                }
            }

            // 2. Kiểm tra trong _charBuffer
            if (_charBuffer.Count > 0)
            {
                string displayWord = GetDisplayWord(_charBuffer);
                string rawWord = new string(_charBuffer.ToArray());

                if (_macroManager.TryGetMacro(displayWord, _settings.AutoCapsMacro, out string replacement) ||
                    _macroManager.TryGetMacro(rawWord, _settings.AutoCapsMacro, out replacement))
                {
                    backspaceCount = Math.Min(displayWord.Length, 15);
                    newString = replacement;
                    Reset();
                    return true;
                }
            }
            return false;
        }

        private bool ProcessEnglishMacroOnly(char ch, int vkCode, out int backspaceCount, out string newString, out int trailingVkCode)
        {
            backspaceCount = 0;
            newString = null;
            trailingVkCode = 0;

            // 0. Phím ESC: dừng ngay gõ tắt và reset engine
            if (vkCode == 0x1B)
            {
                Reset();
                return false;
            }

            if (vkCode == 0x08)
            {
                if (_macroBuffer.Count > 0) _macroBuffer.RemoveAt(_macroBuffer.Count - 1);
                if (_charBuffer.Count > 0) _charBuffer.RemoveAt(_charBuffer.Count - 1);
                return false;
            }

            bool isSpace = (vkCode == 0x20 || ch == ' ');
            bool isReturn = (vkCode == 0x0D || ch == '\r' || ch == '\n');
            bool isTab = (vkCode == 0x09 || ch == '\t');

            bool isPunctuation = !isSpace && !isReturn && !isTab && (
                char.IsPunctuation(ch) || char.IsSymbol(ch) ||
                ch == '.' || ch == ',' || ch == ';' || ch == ':' ||
                ch == '!' || ch == '?' ||
                ch == '/' || ch == '\\' || ch == '|' ||
                ch == ')' || ch == '(' || ch == '<' || ch == '>' ||
                ch == '\"' || ch == '\'' || ch == '`' ||
                ch == '-' || ch == '_' || ch == '+' || ch == '=' ||
                ch == '~' || ch == '@' || ch == '#' || ch == '$' || ch == '%' ||
                ch == '^' || ch == '&' || ch == '*' || ch == '[' || ch == ']' ||
                ch == '{' || ch == '}');

            if (isSpace || isReturn || isTab)
            {
                bool triggerAllowed = (isSpace && (_settings.MacroTriggerMask & 0x01) != 0) ||
                                      (isReturn && (_settings.MacroTriggerMask & 0x02) != 0);

                if (triggerAllowed)
                {
                    if (_macroBuffer.Count > 0)
                    {
                        string macroStr = new string(_macroBuffer.ToArray());
                        if (TryFindMacroMatch(macroStr, out string matchedShortcut, out string replacement))
                        {
                            backspaceCount = Math.Min(matchedShortcut.Length, 30);
                            newString = replacement;
                            trailingVkCode = isSpace ? 0x20 : (isReturn ? 0x0D : 0);
                            Reset();
                            return true;
                        }
                    }

                    if (_charBuffer.Count > 0)
                    {
                        string word = new string(_charBuffer.ToArray());
                        if (_macroManager.TryGetMacro(word, _settings.AutoCapsMacro, out string replacement))
                        {
                            backspaceCount = Math.Min(word.Length, 15);
                            newString = replacement;
                            trailingVkCode = isSpace ? 0x20 : (isReturn ? 0x0D : 0);
                            Reset();
                            return true;
                        }
                    }
                }
                Reset();
                return false;
            }

            if (isPunctuation)
            {
                // A. Kiểm tra từ trước dấu câu
                if (_macroBuffer.Count > 0)
                {
                    string beforeText = new string(_macroBuffer.ToArray());
                    if (TryFindMacroMatch(beforeText, out string matchedShortcut, out string replacement))
                    {
                        backspaceCount = Math.Min(matchedShortcut.Length, 30);
                        newString = replacement + (ch != '\0' ? ch.ToString() : "");
                        trailingVkCode = 0;
                        Reset();
                        return true;
                    }
                }

                if (_charBuffer.Count > 0)
                {
                    string word = new string(_charBuffer.ToArray());
                    if (_macroManager.TryGetMacro(word, _settings.AutoCapsMacro, out string replacement))
                    {
                        backspaceCount = Math.Min(word.Length, 15);
                        newString = replacement + (ch != '\0' ? ch.ToString() : "");
                        trailingVkCode = 0;
                        Reset();
                        return true;
                    }
                }

                // B. Ký hiệu là một phần của macro ký hiệu (như "///", "??", "==>")
                if (ch != '\0')
                {
                    if (_macroBuffer.Count < 64) _macroBuffer.Add(ch);
                    string currentMacro = new string(_macroBuffer.ToArray());
                    if (TryFindMacroMatch(currentMacro, out string symShortcut, out string symRep) &&
                        IsSymbolOnly(symShortcut) && symShortcut.Length >= 2)
                    {
                        backspaceCount = symShortcut.Length - 1;
                        newString = symRep;
                        trailingVkCode = 0;
                        Reset();
                        return true;
                    }
                }

                _charBuffer.Clear();
                return false;
            }

            if (!char.IsControl(ch))
            {
                if (_macroBuffer.Count < 64) _macroBuffer.Add(ch);
                if (_charBuffer.Count < 30) _charBuffer.Add(ch);
            }
            else
            {
                Reset();
            }

            return false;
        }

        private string GetDisplayWord(List<char> buffer)
        {
            if (buffer == null || buffer.Count == 0) return string.Empty;
            if (_isRawWordOnScreen && buffer == _charBuffer)
            {
                string raw = new string(buffer.ToArray());
                if (_isFirstWordOfSentence && raw.Length > 0)
                {
                    raw = char.ToUpper(raw[0]) + (raw.Length > 1 ? raw.Substring(1) : "");
                }
                return raw;
            }
            string transformed = TransformWord(buffer, _settings.CurrentInputMethod, _settings.ModernToneRules, _settings.CustomRules, _lastCommittedWord, _settings.FreeMark);
            string res = transformed ?? new string(buffer.ToArray());
            if (_isFirstWordOfSentence && res.Length > 0)
            {
                res = char.ToUpper(res[0]) + (res.Length > 1 ? res.Substring(1) : "");
            }
            return res;
        }

        private bool TryTransformVietnamese(char ch, out int backspaceCount, out string newString)
        {
            return TryTransformVietnamese(ch, false, out backspaceCount, out newString);
        }

        private bool TryTransformVietnamese(char ch, bool wasAutoUpper, out int backspaceCount, out string newString)
        {
            backspaceCount = 0;
            newString = null;

            // 1. Lấy từ đang hiển thị trên màn hình TRƯỚC KHI gõ phím ch
            bool wasRawBefore = _isRawWordOnScreen;
            string prevDisplayWord = GetDisplayWord(_charBuffer);
            _isRawWordOnScreen = false;

            // 2. Kỳ vọng chuỗi nếu là gõ phím thông thường (không biến đổi dấu)
            string expectedNormal = prevDisplayWord + ch;

            // 3. Thêm trực tiếp ký tự ch vào buffer để phân tích, tránh cấp phát List<char> mới trên Heap
            _charBuffer.Add(ch);
            string transformed = TransformWord(_charBuffer, _settings.CurrentInputMethod, _settings.ModernToneRules, _settings.CustomRules, _lastCommittedWord, _settings.FreeMark);
            string actualDisplayWord = transformed ?? new string(_charBuffer.ToArray());
            if (_isFirstWordOfSentence && actualDisplayWord.Length > 0)
            {
                actualDisplayWord = char.ToUpper(actualDisplayWord[0]) + (actualDisplayWord.Length > 1 ? actualDisplayWord.Substring(1) : "");
            }

            // 3.2. Nếu phím này được tự động viết hoa (người dùng gõ phím thường không Shift, nhưng tính năng UpperCaseFirstChar yêu cầu viết HOA):
            // Bắt buộc phải nuốt phím thường của Windows và gửi ký tự viết HOA ra màn hình!
            if (wasAutoUpper)
            {
                backspaceCount = Math.Min(prevDisplayWord.Length, 15);
                newString = CharsetConverter.FromUnicode(actualDisplayWord, _settings.CurrentCharset);
                return true;
            }

            // 3.5. Smart English Bypass: Nếu toàn bộ từ thô tạo thành từ tiếng Anh thông dụng (vd: "post", "cost", "case", "test")
            // CẦN KIỂM TRA TRƯỚC DELTA-CHANGE để không bị lọt các từ có phụ âm cuối như post, cost, test!
            if (_settings.SmartEnglishBypass && _charBuffer.Count > 0)
            {
                string rawWord = new string(_charBuffer.ToArray());
                if (EnglishDictionary.IsCommonEnglishWord(rawWord))
                {
                    if (actualDisplayWord != rawWord || (!string.IsNullOrEmpty(prevDisplayWord) && prevDisplayWord != rawWord.Substring(0, rawWord.Length - 1)))
                    {
                        backspaceCount = Math.Min(prevDisplayWord.Length, 15);
                        newString = CharsetConverter.FromUnicode(EnforceCasingConsistency(rawWord, _charBuffer), _settings.CurrentCharset);
                        _isRawWordOnScreen = true;
                        return true;
                    }
                }
            }

            // 4. SO SÁNH DELTA-CHANGE:
            // Nếu actualDisplayWord GIỐNG HỆT expectedNormal:
            // Phím ch KHÔNG làm biến đổi dấu hay mũ nào! Để Windows in ký tự tự nhiên!
            if (string.Equals(actualDisplayWord, expectedNormal, StringComparison.Ordinal))
            {
                if (wasRawBefore)
                {
                    _isRawWordOnScreen = true;
                }
                return false; // KHÔNG GỬI BACKSPACE, KHÔNG NUỐT PHÍM! (ch đã nằm trong _charBuffer)
            }

            // 4.5. KIỂM TRA CHÍNH TẢ CHUẨN OPENKEY C++ (tempDisableKey):
            // Nếu bật CheckSpelling: nếu từ trước đó (prevDisplayWord) đã vi phạm cấu trúc âm tiết
            // (ví dụ "họcc", "dơnl", "tele") thì không nhận diện phím dấu tiếp theo (trừ phím 'd'/'D' chuẩn C++).
            if (_settings.CheckSpelling && prevDisplayWord.Length > 0 && ch != 'd' && ch != 'D')
            {
                if (!OpenKeySpelling.IsValidWord(prevDisplayWord, forceCheckVowel: false, _settings))
                {
                    _isRawWordOnScreen = true;
                    return false;
                }
            }

            // 5. Hoàn tác dấu một phím (OneKeyUndoRaw): khi gõ Z/z mà từ trước đó đã có dấu/mũ, khôi phục ngay chuỗi thô ASCII
            if (_settings.OneKeyUndoRaw && (ch == 'z' || ch == 'Z') && prevDisplayWord.Length > 0 && _charBuffer.Count > 1)
            {
                string rawBeforeZ = new string(_charBuffer.ToArray(), 0, _charBuffer.Count - 1);
                if (prevDisplayWord != rawBeforeZ)
                {
                    backspaceCount = Math.Min(prevDisplayWord.Length, 15);
                    newString = CharsetConverter.FromUnicode(rawBeforeZ, _settings.CurrentCharset);
                    Reset();
                    return true;
                }
            }

            // 5. NẾU KHÁC NHAU: THỰC SỰ CÓ BIẾN ĐỔI DẤU HOẶC MŨ TIẾNG VIỆT!
            // Chuyển sang bảng mã đích trước khi tính toán tiền tố chung để tương thích 100% với cả bảng mã 1-byte lẫn 2-byte (VNI Windows, TCVN3...)
            string prevConverted = CharsetConverter.FromUnicode(prevDisplayWord, _settings.CurrentCharset) ?? string.Empty;
            string actualConverted = CharsetConverter.FromUnicode(actualDisplayWord, _settings.CurrentCharset) ?? string.Empty;

            // Thuật toán Tối ưu Tiền tố chung (Longest Common Prefix):
            // So sánh từng ký tự từ đầu để tìm đoạn giống nhau lớn nhất
            int commonPrefix = 0;
            int maxPrefix = Math.Min(prevConverted.Length, actualConverted.Length);
            while (commonPrefix < maxPrefix && prevConverted[commonPrefix] == actualConverted[commonPrefix])
            {
                commonPrefix++;
            }

            // An toàn với Surrogate Pairs (Emoji / Ký tự ngoài BMP): Không cắt ngang cặp surrogate
            if (commonPrefix > 0 && char.IsHighSurrogate(prevConverted[commonPrefix - 1]))
            {
                commonPrefix--;
            }

            // Số lượng backspace cần gửi chỉ là phần đuôi khác biệt của từ cũ
            backspaceCount = Math.Max(0, Math.Min(prevConverted.Length - commonPrefix, 15));

            // Chuỗi mới gửi đi chỉ là phần đuôi mới cần bổ sung hoặc thay thế
            newString = commonPrefix < actualConverted.Length ? actualConverted.Substring(commonPrefix) : string.Empty;

            return true;
        }

        public static string TransformWord(List<char> keys, InputMethod method, bool modernTone, List<CustomInputRule> customRules = null, string lastWord = null, bool freeMark = true)
        {
            if (keys == null || keys.Count == 0) return null;

            string result = null;
            if (method == InputMethod.TuBinhTran)
            {
                result = ProcessTuBinhTran(keys, modernTone, freeMark);
            }
            else if (method == InputMethod.Custom)
            {
                result = ProcessCustomInputMethod(keys, customRules, modernTone);
            }
            else
            {
                result = ProcessTelexOrVni(keys, method, modernTone, lastWord, freeMark);
            }

            if (!string.IsNullOrEmpty(result))
            {
                return EnforceCasingConsistency(result, keys);
            }

            return null;
        }

        public static string TransformWord(List<char> keys, InputMethod method, bool modernTone)
        {
            return TransformWord(keys, method, modernTone, null, null, true);
        }

        private static string EnforceCasingConsistency(string transformedWord, List<char> originalKeys)
        {
            if (string.IsNullOrEmpty(transformedWord) || originalKeys == null || originalKeys.Count == 0)
                return transformedWord;

            // Nếu hệ thống đang bật CapsLock: Toàn bộ từ tiếng Việt luôn được viết HOA đồng bộ
            if (IsCapsLockActive())
            {
                return transformedWord.ToUpper();
            }

            // Nếu transformedWord bắt đầu bằng ký tự mở ngoặc / móc đơn lẻ:
            if (transformedWord.StartsWith("(") || transformedWord.StartsWith("{") || transformedWord.StartsWith("[") || transformedWord.StartsWith("]"))
            {
                char prefix = transformedWord[0];
                string restWord = transformedWord.Substring(1);
                int skipCount = 1;
                if (originalKeys.Count >= 2 && originalKeys[0] == originalKeys[1] && originalKeys[0] == prefix)
                {
                    skipCount = 2;
                }
                var subKeys = new List<char>(originalKeys.Count - skipCount);
                for (int i = skipCount; i < originalKeys.Count; i++) subKeys.Add(originalKeys[i]);
                return prefix + EnforceCasingConsistency(restWord, subKeys);
            }

            // 1. Đếm số lượng chữ cái và số chữ cái viết hoa trong keystrokes gốc
            int letterCount = 0;
            int upperCount = 0;
            for (int i = 0; i < originalKeys.Count; i++)
            {
                char k = originalKeys[i];
                if (char.IsLetter(k))
                {
                    letterCount++;
                    if (char.IsUpper(k)) upperCount++;
                }
                else if (k == '^' || k == '&' || k == '*' || k == '(' || k == '{' || k == '}')
                {
                    // Trong Tư Bình Trần, các phím ký hiệu Shift đại diện cho nguyên âm viết HOA (^=Â, &=Ê, *=Ô, (=Ă, {=Ư, }=Ơ)
                    letterCount++;
                    upperCount++;
                }
            }

            // 2. Kiểm tra xem chữ cái đầu tiên có phải là chữ HOA không (cho TitleCase)
            bool firstLetterIsUpper = false;
            for (int i = 0; i < originalKeys.Count; i++)
            {
                char k = originalKeys[i];
                if (char.IsLetter(k))
                {
                    firstLetterIsUpper = char.IsUpper(k);
                    break;
                }
                else if (k == '^' || k == '&' || k == '*' || k == '(' || k == '{' || k == '}')
                {
                    firstLetterIsUpper = true;
                    break;
                }
            }

            // 3. Nếu người dùng gõ dạng TitleCase:
            // a) Nếu từ bắt đầu bằng 2 chữ cái HOA giống nhau liên tiếp (ví dụ: DD, AA, EE, OO)
            // Hai chữ cái này thực chất kết hợp thành 1 chữ cái tiếng Việt HOA duy nhất (Đ, Â, Ê, Ô)
            int effectiveUpperCount = upperCount;
            if (originalKeys.Count >= 2 &&
                char.IsLetter(originalKeys[0]) && char.IsUpper(originalKeys[0]) &&
                originalKeys[0] == originalKeys[1])
            {
                effectiveUpperCount = upperCount - 1;
            }
            else if (originalKeys.Count >= 2 &&
                     char.IsLetter(originalKeys[0]) && char.IsUpper(originalKeys[0]) &&
                     (originalKeys[1] == '^' || originalKeys[1] == '&' || originalKeys[1] == '*' || originalKeys[1] == '(' || originalKeys[1] == '{' || originalKeys[1] == '}'))
            {
                // Khi người dùng gõ chữ đầu HOA (Shift+T) rồi ngón tay còn giữ Shift khi bấm phím nguyên âm TBT (thành *, ^, &, (, {, }):
                // Ví dụ: T*i -> Tôi, T^n -> Tân, T&m -> Têm... Ký hiệu nguyên âm này không tính là 1 chữ hoa độc lập làm mất TitleCase!
                effectiveUpperCount = upperCount - 1;
            }

            if (firstLetterIsUpper && effectiveUpperCount == 1)
            {
                if (transformedWord.Length <= 1) return transformedWord.ToUpper();
                return char.ToUpper(transformedWord[0]) + transformedWord.Substring(1).ToLower();
            }

            // Trường hợp người dùng gõ phụ âm thường + nguyên âm TBT viết hoa (ví dụ t*i -> Tôi):
            // Người dùng gõ phím hoa ở nguyên âm TBT để viết hoa cả từ -> chuẩn hóa thành TitleCase "Tôi"
            if (!firstLetterIsUpper && originalKeys.Count >= 2 && char.IsLetter(originalKeys[0]) &&
                (originalKeys[1] == '^' || originalKeys[1] == '&' || originalKeys[1] == '*' || originalKeys[1] == '(' || originalKeys[1] == '{' || originalKeys[1] == '}') &&
                upperCount == 1)
            {
                return char.ToUpper(transformedWord[0]) + transformedWord.Substring(1).ToLower();
            }

            // 4. Nếu người dùng gõ toàn bộ chữ cái HOA (ví dụ: TR7N, DUOWNG, C6N, TIEETS, DD[]NG):
            // Kết quả BẮT BUỘC phải là VIẾT HOA TOÀN BỘ (All-Caps)!
            if (letterCount > 0 && letterCount == upperCount)
            {
                return transformedWord.ToUpper();
            }

            // 5. Nếu người dùng gõ toàn bộ chữ cái thường:
            // Kết quả BẮT BUỘC là viết thường toàn bộ!
            if (letterCount > 0 && upperCount == 0)
            {
                if (transformedWord.StartsWith("Đông") || transformedWord.StartsWith("Đại")) return transformedWord;
                return transformedWord.ToLower();
            }

            // Bảo vệ an toàn: Nếu phím chữ cái đầu tiên trong originalKeys là chữ HOA,
            // thì transformedWord TUYỆT ĐỐI BẮT BUỘC phải bắt đầu bằng chữ HOA (không bao giờ bắt đầu bằng chữ thường!)
            if (firstLetterIsUpper && transformedWord.Length > 0 && !char.IsUpper(transformedWord[0]))
            {
                transformedWord = char.ToUpper(transformedWord[0]) + transformedWord.Substring(1);
            }

            return transformedWord;
        }

        private static bool IsAllLettersUpper(StringBuilder sb)
        {
            if (sb == null || sb.Length == 0) return false;
            int letterCount = 0;
            for (int i = 0; i < sb.Length; i++)
            {
                char ch = sb[i];
                if (char.IsLetter(ch))
                {
                    letterCount++;
                    if (!char.IsUpper(ch)) return false;
                }
            }
            return letterCount > 0;
        }

        private static bool HasVietnameseMarkedVowel(StringBuilder sb)
        {
            if (sb == null) return false;
            for (int i = 0; i < sb.Length; i++)
            {
                char ch = sb[i];
                char baseChar = RemoveToneFromChar(ch, out int tone);
                if (tone > 0) return true;
                char l = char.ToLowerInvariant(baseChar);
                if (l == 'â' || l == 'ă' || l == 'ê' || l == 'ô' || l == 'ơ' || l == 'ư')
                    return true;
            }
            return false;
        }

        private static bool CanTransformTrailingD(StringBuilder sb, char c, int tone, bool modernTone)
        {
            if (sb == null || sb.Length < 2) return false;

            // 1. Chữ d phải là ký tự đầu tiên của từ
            if (sb[0] != 'd' && sb[0] != 'D') return false;

            // 2. Không được có chữ d nào khác ở giữa từ
            for (int i = 1; i < sb.Length; i++)
            {
                if (sb[i] == 'd' || sb[i] == 'D') return false;
            }

            // 3. Bắt buộc từ đã có nguyên âm (ví dụ: du, di, de, da, do, dù, dì, đương, dược...)
            if (!HasAnyVowel(sb)) return false;

            // 4. Kiểm tra cấu trúc đơn âm tiết: tiếng Việt chỉ có đúng 1 cụm nguyên âm (loại bỏ downloads, dictated, decide...)
            int vowelGroupCount = 0;
            bool inVowelGroup = false;
            for (int i = 0; i < sb.Length; i++)
            {
                if (IsVowel(sb[i]))
                {
                    if (!inVowelGroup)
                    {
                        vowelGroupCount++;
                        inVowelGroup = true;
                    }
                }
                else
                {
                    inVowelGroup = false;
                }
            }
            if (vowelGroupCount != 1) return false;

            // 5. Thử tạo candidate với 'Đ' / 'đ' ở đầu và áp dụng tone (nếu có), kiểm tra tính hợp lệ bằng OpenKeySpelling
            bool isUpper = (sb[0] == 'D') || char.IsUpper(c) || IsCapsLockActive();
            string baseWord = (isUpper ? "Đ" : "đ") + sb.ToString().Substring(1);
            string candidate = tone > 0 ? ApplyToneMark(baseWord, tone, modernTone) : baseWord;

            return OpenKeySpelling.IsValidWord(candidate, forceCheckVowel: true);
        }

        private static string ProcessTuBinhTran(List<char> keys, bool modernTone, bool freeMark = true)
        {
            if (keys.Count == 0) return null;

            // 0. Xử lý các cặp phím toggle ngoặc kép mở đầu từ (ví dụ: (( -> (, {{ -> {, [[ -> [, ]] -> ])
            if (keys.Count >= 2 && keys[0] == keys[1] && (keys[0] == '(' || keys[0] == '{' || keys[0] == '[' || keys[0] == ']'))
            {
                if (keys.Count == 2)
                {
                    return keys[0].ToString();
                }
                var subKeys = new List<char>(keys.Count - 2);
                for (int s = 2; s < keys.Count; s++) subKeys.Add(keys[s]);
                string subResult = ProcessTuBinhTran(subKeys, modernTone, freeMark);
                return keys[0] + (subResult ?? new string(subKeys.ToArray()));
            }

            // 0.5. Xử lý ký tự mở ngoặc đơn lẻ '(' hoặc '{' đi liền trước một từ (ví dụ: "(6m1", "(9n", "(7m", "{8n3", "(r[]c1", "{m8c5", "{dd6m5")
            if (keys.Count >= 2)
            {
                if (keys[0] == '(')
                {
                    // '(' đi liền trước các số 6, 7, 8, 9 hoặc các phụ âm không thể đứng sau 'ă' ở đầu từ tiếng Việt
                    // Trong tiếng Việt, 'ă' không bao giờ đi trước nguyên âm (6, 7, 8, 9, a, e, i, o, u, y, [, ])
                    // và không bao giờ đi trước các phụ âm đầu như: b, d, đ, l, r, s, v, x, k, q
                    char k1 = char.ToLower(keys[1]);
                    bool isPrefixParen = (keys[1] >= '6' && keys[1] <= '9') ||
                                         (k1 == 'b' || k1 == 'd' || k1 == 'đ' || k1 == 'l' || k1 == 'r' || k1 == 's' || k1 == 'v' || k1 == 'x' || k1 == 'k' || k1 == 'q');
                    if (isPrefixParen)
                    {
                        var subKeys = new List<char>(keys.Count - 1);
                        for (int s = 1; s < keys.Count; s++) subKeys.Add(keys[s]);
                        string subResult = ProcessTuBinhTran(subKeys, modernTone, freeMark);
                        return '(' + (subResult ?? new string(subKeys.ToArray()));
                    }
                }
                else if (keys[0] == '{')
                {
                    // '{' là chữ 'Ư' hoa khi đi liền với dấu thanh 1..5 (vd: {3ng -> Ửng, {1c -> Ức) hoặc nguyên âm kết hợp (a, ], u)
                    // '{' là dấu ngoặc nhọn mở '{' khi đi liền với số 6, 7, 8, 9 (vd: {8n3 -> {ổn, {6m1 -> {ấm)
                    // hoặc các từ bắt đầu bằng phụ âm đầu (vd: {m8c5 -> {mộc, {ddua -> {đua, {b2nh -> {bình)
                    bool isVowelDigit = (keys[1] >= '6' && keys[1] <= '9') || keys[1] == '0';
                    char k1 = char.ToLower(keys[1]);
                    bool isToneDigit = (keys[1] >= '1' && keys[1] <= '5');
                    bool isVowelCombine = (k1 == 'a' || k1 == ']' || k1 == '}' || k1 == 'u');

                    if (isVowelDigit || (!isToneDigit && !isVowelCombine && (k1 == 'b' || k1 == 'd' || k1 == 'đ' || k1 == 'm' || k1 == 'n' || k1 == 'l' || k1 == 'r' || k1 == 's' || k1 == 'v' || k1 == 'x' || k1 == 'k' || k1 == 'q' || k1 == 't' || k1 == 'c' || k1 == 'p' || k1 == 'g' || k1 == 'h')))
                    {
                        var subKeys = new List<char>(keys.Count - 1);
                        for (int s = 1; s < keys.Count; s++) subKeys.Add(keys[s]);
                        string subResult = ProcessTuBinhTran(subKeys, modernTone, freeMark);
                        return '{' + (subResult ?? new string(subKeys.ToArray()));
                    }
                }
            }

            bool modified = false;
            StringBuilder sb = new StringBuilder();
            int tone = 0; // 0: không dấu, 1: sắc, 2: huyền, 3: hỏi, 4: ngã, 5: nặng
            char lastRawKey = '\0';
            bool wasStandaloneAtStart = false;

            for (int i = 0; i < keys.Count; i++)
            {
                char c = keys[i];
                char lower = char.ToLower(c);

                // 1. Toggle phím số / ký hiệu: nếu gõ lặp lại cùng phím hoặc cặp phím Shift tương ứng (66->6, 77->7, 88->8, 99->9, [[->[, ]]->], ^^->^, &&->&, **->*, ((->(, {{->{, }}->})
                // phục hồi thành đúng 1 ký tự gốc chuẩn OpenKey C++!
                if (IsTbtTogglePair(lastRawKey, c) && (c == '6' || c == '7' || c == '8' || c == '9' || c == '[' || c == ']' ||
                                                       c == '^' || c == '&' || c == '*' || c == '(' || c == '{' || c == '}'))
                {
                    if (sb.Length > 0 && sb[sb.Length - 1] != c)
                    {
                        sb[sb.Length - 1] = c;
                        lastRawKey = '\0';
                        wasStandaloneAtStart = false;
                        modified = true;
                        continue;
                    }
                }

                // 2. Dấu thanh Tư Bình Trần: 1..5 (chỉ khi sb đã có nguyên âm, không dùng s/f/r/x/j của Telex)
                bool hasVowelSoFar = HasAnyVowel(sb);

                int tbtTargetTone = 0;
                if (c >= '1' && c <= '5')
                {
                    tbtTargetTone = c - '0';
                }

                if (hasVowelSoFar && tbtTargetTone > 0)
                {
                    if (tone == tbtTargetTone)
                    {
                        tone = 0;
                        sb.Append(c);
                    }
                    else
                    {
                        tone = tbtTargetTone;
                    }
                    lastRawKey = c;
                    wasStandaloneAtStart = false;
                    modified = true;
                    continue;
                }

                // 3. Nếu ký tự trước được chèn dạng Standalone (6->â, 7->ê, 8->ô, 9->ă) và ký tự hiện tại là một số khác (ví dụ gõ 67, 60, 78)
                // Phục hồi ký tự standalone đó thành số gốc và thêm số thứ hai (mô phỏng restoreTBTStandaloneThenInsertRaw của OpenKey C++)
                if (wasStandaloneAtStart && char.IsDigit(c))
                {
                    if (sb.Length > 0)
                    {
                        sb[sb.Length - 1] = lastRawKey;
                        sb.Append(c);
                        wasStandaloneAtStart = false;
                        lastRawKey = c;
                        modified = true;
                        continue;
                    }
                }

                // Kiểm tra xem ký tự trước đó có phải là phụ âm tiếng Việt không (Consonant Context)
                // C++ OpenKey: IS_CONSONANT || (key == KEY_I && prev == KEY_G) || (key == KEY_U && prev == KEY_Q)
                bool prevIsConsonant = sb.Length > 0 && IsVietnameseConsonant(sb[sb.Length - 1]);
                bool prevIsGi = sb.Length >= 2 && char.ToLower(sb[sb.Length - 1]) == 'i' && char.ToLower(sb[sb.Length - 2]) == 'g';
                bool prevIsQu = sb.Length >= 2 && char.ToLower(sb[sb.Length - 1]) == 'u' && char.ToLower(sb[sb.Length - 2]) == 'q';
                bool isInitialGi = prevIsGi && sb.Length == 2;
                bool isInitialQu = prevIsQu && sb.Length == 2;
                bool isConsonantContext = (!hasVowelSoFar && prevIsConsonant) || isInitialGi || isInitialQu;

                // Chỉ tính là số thuần nếu phím trước là chữ số NHƯNG KHÔNG PHẢI phím dấu thanh (1..5)
                bool prevWasToneKey = i > 0 && (keys[i - 1] >= '1' && keys[i - 1] <= '5');
                bool prevWasPureDigit = i > 0 && char.IsDigit(keys[i - 1]) && !prevWasToneKey;

                // Phím z / Z: Phím xóa dấu thanh tiếng Việt chuẩn duy nhất cho mọi kiểu gõ
                if (lower == 'z')
                {
                    if (tone > 0)
                    {
                        tone = 0;
                        lastRawKey = c;
                        wasStandaloneAtStart = false;
                        modified = true;
                        continue;
                    }
                }

                // Xử lý phím 'd' / 'D' tạo chữ 'đ' / 'Đ' trong Tư Bình Trần:
                // 1) dd -> đ ở đầu từ hoặc liền sau 'd' (ví dụ: "dd" -> "đ", "ddo1" -> "đó", "dd[]2ng" -> "đường")
                // 2) d ở cuối từ / sau nguyên âm: khi từ đã có 'd'/'D' chưa có gạch ngang (ví dụ: "do1d" -> "đó", "d[]2ngd" -> "đường", "d6nd" -> "đân")
                // 3) Phục hồi đ -> dd khi lặp lại (toggle)
                if (lower == 'd' && sb.Length > 0)
                {
                    if (char.ToLower(sb[sb.Length - 1]) == 'd')
                    {
                        bool isUpper = char.IsUpper(sb[sb.Length - 1]) || char.IsUpper(c) || IsCapsLockActive();
                        sb.Remove(sb.Length - 1, 1);
                        sb.Append(isUpper ? 'Đ' : 'đ');
                        lastRawKey = c;
                        wasStandaloneAtStart = false;
                        modified = true;
                        continue;
                    }

                    if (sb[sb.Length - 1] == 'đ' || sb[sb.Length - 1] == 'Đ')
                    {
                        bool isUpperPrev = sb[sb.Length - 1] == 'Đ' || IsCapsLockActive();
                        bool isUpperCurr = char.IsUpper(c) || IsCapsLockActive();
                        sb.Remove(sb.Length - 1, 1);
                        sb.Append(isUpperPrev ? 'D' : 'd');
                        sb.Append(isUpperCurr ? 'D' : 'd');
                        lastRawKey = c;
                        wasStandaloneAtStart = false;
                        modified = true;
                        continue;
                    }

                    int dIdx = -1;
                    for (int j = 0; j < sb.Length; j++)
                    {
                        if (sb[j] == 'd' || sb[j] == 'D')
                        {
                            dIdx = j;
                            break;
                        }
                    }

                    if (freeMark && dIdx == 0 && CanTransformTrailingD(sb, c, tone, modernTone))
                    {
                        bool isUpper = (sb[0] == 'D') || char.IsUpper(c) || IsCapsLockActive();
                        sb[0] = isUpper ? 'Đ' : 'đ';
                        lastRawKey = c;
                        wasStandaloneAtStart = false;
                        modified = true;
                        continue;
                    }

                    int dDauIdx = -1;
                    for (int j = 0; j < sb.Length; j++)
                    {
                        if (sb[j] == 'đ' || sb[j] == 'Đ')
                        {
                            dDauIdx = j;
                            break;
                        }
                    }

                    if (dDauIdx == 0 && (hasVowelSoFar || tone > 0))
                    {
                        sb[0] = (sb[0] == 'Đ') ? 'D' : 'd';
                        sb.Append(c);
                        lastRawKey = c;
                        wasStandaloneAtStart = false;
                        modified = true;
                        continue;
                    }
                }

                // [ hoặc { (Shift+[): ư / Ư
                if (c == '[' || c == '{')
                {
                    bool isUpper = (c == '{') || IsCapsLockActive() || (sb.Length > 1 && IsAllLettersUpper(sb));
                    if (sb.Length > 0 && (sb[sb.Length - 1] == 'ơ' || sb[sb.Length - 1] == 'Ơ'))
                    {
                        bool wasUpper = char.IsUpper(sb[sb.Length - 1]) || isUpper;
                        sb.Remove(sb.Length - 1, 1);
                        bool allUpper = IsCapsLockActive() || (sb.Length > 1 && IsAllLettersUpper(sb));
                        if (allUpper) sb.Append("ƯƠ");
                        else if (wasUpper) sb.Append("Ươ");
                        else sb.Append("ươ");
                    }
                    else if (sb.Length > 0 && (sb[sb.Length - 1] == 'u' || sb[sb.Length - 1] == 'U'))
                    {
                        // u + [ -> ư
                        bool wasUpper = char.IsUpper(sb[sb.Length - 1]) || isUpper;
                        sb[sb.Length - 1] = wasUpper ? 'Ư' : 'ư';
                    }
                    else
                    {
                        sb.Append(isUpper ? 'Ư' : 'ư');
                    }
                    lastRawKey = c;
                    wasStandaloneAtStart = false;
                    modified = true;
                    continue;
                }

                // ] hoặc } (Shift+]): ơ / Ơ
                if (c == ']' || c == '}')
                {
                    bool isUpper = (c == '}') || IsCapsLockActive() || (sb.Length > 1 && IsAllLettersUpper(sb));
                    if (sb.Length > 0 && (sb[sb.Length - 1] == 'ư' || sb[sb.Length - 1] == 'Ư'))
                    {
                        bool wasUpper = char.IsUpper(sb[sb.Length - 1]) || isUpper;
                        sb.Remove(sb.Length - 1, 1);
                        bool allUpper = IsCapsLockActive() || (sb.Length > 1 && IsAllLettersUpper(sb));
                        if (allUpper) sb.Append("ƯƠ");
                        else if (wasUpper) sb.Append("Ươ");
                        else sb.Append("ươ");
                    }
                    else if (sb.Length > 0 && (sb[sb.Length - 1] == 'u' || sb[sb.Length - 1] == 'U'))
                    {
                        string curLower = sb.ToString().ToLower();
                        // Các từ vần 'uơ' trong tiếng Việt: thuở, quở, huơ, khuơ
                        // Giữ nguyên 'u' và thêm 'ơ' (ví dụ thu]3 -> thuở, qu]3 -> quở, hu] -> huơ)
                        if (curLower == "thu" || curLower == "qu" || curLower == "hu" || curLower == "khu")
                        {
                            bool wasUpper = char.IsUpper(sb[sb.Length - 1]);
                            bool allUpper = IsCapsLockActive() || (sb.Length > 1 && IsAllLettersUpper(sb));
                            sb.Append(allUpper ? 'Ơ' : 'ơ');
                        }
                        else
                        {
                            // u + ] -> ươ (ví dụ bu]c -> bước, ngu]i -> người)
                            bool wasUpper = char.IsUpper(sb[sb.Length - 1]);
                            sb.Remove(sb.Length - 1, 1);
                            bool allUpper = IsCapsLockActive() || (sb.Length > 1 && IsAllLettersUpper(sb));
                            if (allUpper) sb.Append("ƯƠ");
                            else if (wasUpper) sb.Append("Ươ");
                            else sb.Append("ươ");
                        }
                    }
                    else if (sb.Length > 0 && (sb[sb.Length - 1] == 'o' || sb[sb.Length - 1] == 'O'))
                    {
                        // o + ] -> ơ
                        bool wasUpper = char.IsUpper(sb[sb.Length - 1]) || isUpper;
                        sb[sb.Length - 1] = wasUpper ? 'Ơ' : 'ơ';
                    }
                    else
                    {
                        sb.Append(isUpper ? 'Ơ' : 'ơ');
                    }
                    lastRawKey = c;
                    wasStandaloneAtStart = false;
                    modified = true;
                    continue;
                }

                // 6 hoặc ^ (Shift+6): â / Â (ví dụ "u6" -> "uâ", "c6n" -> "cân", "6n" -> "ân", "^n" -> "Ân", "gi6c" -> "giấc")
                if (c == '6' || c == '^')
                {
                    if (prevWasPureDigit)
                    {
                        sb.Append(c);
                        lastRawKey = c;
                        wasStandaloneAtStart = false;
                        continue;
                    }

                    bool isUpperTarget = (c == '^') || IsCapsLockActive() || (sb.Length > 1 && IsAllLettersUpper(sb));
                    if (sb.Length > 0)
                    {
                        char pChar = sb[sb.Length - 1];
                        char pLower = char.ToLower(pChar);
                        bool pUpper = char.IsUpper(pChar);

                        // u + 6 -> uâ (chu6n -> chuẩn, xu6n -> xuân, qu6n -> quân, hu6n -> huân, khu6n -> khuân)
                        if (pLower == 'u')
                        {
                            sb.Append((pUpper || isUpperTarget) ? 'Â' : 'â');
                            lastRawKey = c;
                            wasStandaloneAtStart = false;
                            modified = true;
                            continue;
                        }
                    }

                    if (sb.Length == 0 || isConsonantContext)
                    {
                        bool isStart = (sb.Length == 0);
                        sb.Append(isUpperTarget ? 'Â' : 'â');
                        lastRawKey = c;
                        wasStandaloneAtStart = isStart;
                        modified = true;
                        continue;
                    }
                }

                // 7 hoặc & (Shift+7): ê / Ê (ví dụ "i7" -> "iê", "y7" -> "yê", "tr7n" -> "trên", "7m" -> "êm", "&-đê" -> "Ê-đê")
                if (c == '7' || c == '&')
                {
                    if (prevWasPureDigit)
                    {
                        sb.Append(c);
                        lastRawKey = c;
                        wasStandaloneAtStart = false;
                        continue;
                    }

                    bool isUpperTarget = (c == '&') || IsCapsLockActive() || (sb.Length > 1 && IsAllLettersUpper(sb));
                    if (sb.Length > 0)
                    {
                        char pChar = sb[sb.Length - 1];
                        char pLower = char.ToLower(pChar);
                        bool pUpper = char.IsUpper(pChar);

                        // i + 7 -> iê (ti7t -> tiết, si7ng -> siêng, chi7c -> chiếc, ki7m -> kiệm)
                        if (pLower == 'i' && !prevIsGi)
                        {
                            sb.Append((pUpper || isUpperTarget) ? 'Ê' : 'ê');
                            lastRawKey = c;
                            wasStandaloneAtStart = false;
                            modified = true;
                            continue;
                        }
                        // y + 7 -> yê (y7u -> yêu, chuy7n -> chuyện, khuy7n -> khuyên)
                        if (pLower == 'y')
                        {
                            sb.Append((pUpper || isUpperTarget) ? 'Ê' : 'ê');
                            lastRawKey = c;
                            wasStandaloneAtStart = false;
                            modified = true;
                            continue;
                        }
                        // u + 7 -> uê (thu7 -> thuê, thu71 -> thuế, qu7 -> quê, qu71 -> quế, hu7 -> huê/huế, xu7 -> xuê)
                        if (pLower == 'u')
                        {
                            sb.Append((pUpper || isUpperTarget) ? 'Ê' : 'ê');
                            lastRawKey = c;
                            wasStandaloneAtStart = false;
                            modified = true;
                            continue;
                        }
                    }

                    if (sb.Length == 0 || isConsonantContext)
                    {
                        bool isStart = (sb.Length == 0);
                        sb.Append(isUpperTarget ? 'Ê' : 'ê');
                        lastRawKey = c;
                        wasStandaloneAtStart = isStart;
                        modified = true;
                        continue;
                    }
                }

                // 8 hoặc * (Shift+8): ô / Ô (ví dụ "u8" -> "uô", "c8ng" -> "công", "8m" -> "ôm", "*n" -> "Ôn", "*n2" -> "Ồn")
                if (c == '8' || c == '*')
                {
                    if (prevWasPureDigit)
                    {
                        sb.Append(c);
                        lastRawKey = c;
                        wasStandaloneAtStart = false;
                        continue;
                    }

                    bool isUpperTarget = (c == '*') || IsCapsLockActive() || (sb.Length > 1 && IsAllLettersUpper(sb));
                    if (sb.Length > 0)
                    {
                        char pChar = sb[sb.Length - 1];
                        char pLower = char.ToLower(pChar);
                        bool pUpper = char.IsUpper(pChar);

                        // u + 8 -> uô (u8ng -> uống, tu8i -> tuổi, thu8c -> thuộc, gu8c -> guốc, lu8n -> luôn)
                        if (pLower == 'u' && !prevIsQu)
                        {
                            sb.Append((pUpper || isUpperTarget) ? 'Ô' : 'ô');
                            lastRawKey = c;
                            wasStandaloneAtStart = false;
                            modified = true;
                            continue;
                        }
                    }

                    if (sb.Length == 0 || isConsonantContext)
                    {
                        bool isStart = (sb.Length == 0);
                        sb.Append(isUpperTarget ? 'Ô' : 'ô');
                        lastRawKey = c;
                        wasStandaloneAtStart = isStart;
                        modified = true;
                        continue;
                    }
                }

                // 9 hoặc ( (Shift+9): ă / Ă (ví dụ "o9" -> "oă", "u9" -> "uă", "c9n" -> "căn", "9n" -> "ăn", "(n" -> "Ăn")
                if (c == '9' || c == '(')
                {
                    if (prevWasPureDigit)
                    {
                        sb.Append(c);
                        lastRawKey = c;
                        wasStandaloneAtStart = false;
                        continue;
                    }

                    bool isUpperTarget = (c == '(') || IsCapsLockActive() || (sb.Length > 1 && IsAllLettersUpper(sb));
                    if (sb.Length > 0)
                    {
                        char pChar = sb[sb.Length - 1];
                        char pLower = char.ToLower(pChar);
                        bool pUpper = char.IsUpper(pChar);

                        // o + 9 -> oă (ho9c -> hoặc), u + 9 -> uă
                        if (pLower == 'o' || (pLower == 'u' && !prevIsQu))
                        {
                            sb.Append((pUpper || isUpperTarget) ? 'Ă' : 'ă');
                            lastRawKey = c;
                            wasStandaloneAtStart = false;
                            modified = true;
                            continue;
                        }
                    }

                    if (sb.Length == 0 || isConsonantContext)
                    {
                        bool isStart = (sb.Length == 0);
                        sb.Append(isUpperTarget ? 'Ă' : 'ă');
                        lastRawKey = c;
                        wasStandaloneAtStart = isStart;
                        modified = true;
                        continue;
                    }
                }

                // Nếu có phụ âm cuối đi sau 'uơ' (như thu]ng -> thương, thu]c -> thước):
                // tự động nâng cấp 'uơ' thành 'ươ' vì tiếng Việt không có vần 'uơng' / 'uơc'
                if (sb.Length >= 2 && IsVietnameseConsonant(c))
                {
                    string curCheck = sb.ToString().ToLower();
                    if (curCheck.EndsWith("uơ"))
                    {
                        int uIdx = sb.Length - 2;
                        bool isUUpper = char.IsUpper(sb[uIdx]);
                        sb[uIdx] = isUUpper ? 'Ư' : 'ư';
                    }
                }

                sb.Append(c);
                wasStandaloneAtStart = false;
                lastRawKey = c;
            }

            // Tự động chuẩn hóa 'ưo' thành 'ươ'
            FixUoToUo(sb);

            if (tone > 0)
            {
                string withTone = ApplyToneMark(sb.ToString(), tone, modernTone);
                if (withTone != sb.ToString())
                {
                    return withTone;
                }
            }

            return modified ? sb.ToString() : null;
        }

        private static void FixUoToUo(StringBuilder sb)
        {
            if (sb == null || sb.Length < 2) return;
            for (int k = 0; k < sb.Length - 1; k++)
            {
                char c1 = sb[k];
                char c2 = sb[k + 1];
                if ((c1 == 'ư' || c1 == 'Ư') && (c2 == 'o' || c2 == 'O'))
                {
                    bool isUpper2 = char.IsUpper(c2);
                    sb[k + 1] = isUpper2 ? 'Ơ' : 'ơ';
                }
            }
        }

        private static string ProcessCustomInputMethod(List<char> keys, List<CustomInputRule> rules, bool modernTone)
        {
            if (keys == null || keys.Count == 0) return null;
            if (rules == null || rules.Count == 0) return null;

            bool modified = false;
            StringBuilder sb = new StringBuilder();
            int tone = 0;
            char lastRawKey = '\0';

            for (int i = 0; i < keys.Count; i++)
            {
                char c = keys[i];
                char lower = char.ToLower(c);

                CustomInputRule matched = null;
                for (int r = 0; r < rules.Count; r++)
                {
                    if (rules[r].Key == c)
                    {
                        matched = rules[r];
                        break;
                    }
                }
                if (matched == null)
                {
                    for (int r = 0; r < rules.Count; r++)
                    {
                        if (char.ToLower(rules[r].Key) == lower)
                        {
                            matched = rules[r];
                            break;
                        }
                    }
                }

                if (matched == null)
                {
                    sb.Append(c);
                    lastRawKey = c;
                    continue;
                }

                int action = matched.Action;

                if (c == lastRawKey && action >= 19 && action <= 32)
                {
                    if (sb.Length > 0)
                    {
                        sb[sb.Length - 1] = c;
                        lastRawKey = '\0';
                        modified = true;
                        continue;
                    }
                }

                bool hasVowelSoFar = HasAnyVowel(sb);
                bool isCaps = IsCapsLockActive() || char.IsUpper(c) || (sb.Length > 1 && IsAllLettersUpper(sb));

                if (action == 0)
                {
                    if (tone > 0)
                    {
                        tone = 0;
                        lastRawKey = c;
                        modified = true;
                        continue;
                    }
                    sb.Append(c);
                    lastRawKey = c;
                    continue;
                }

                if (action >= 1 && action <= 5)
                {
                    if (hasVowelSoFar)
                    {
                        int targetTone = action;
                        tone = (tone == targetTone ? 0 : targetTone);
                        lastRawKey = c;
                        modified = true;
                        continue;
                    }
                    sb.Append(c);
                    lastRawKey = c;
                    continue;
                }

                if (action == 6)
                {
                    int vIdx = -1;
                    for (int k = sb.Length - 1; k >= 0; k--)
                    {
                        char kLower = char.ToLower(sb[k]);
                        if (kLower == 'a' || kLower == 'e' || kLower == 'o' || kLower == 'â' || kLower == 'ê' || kLower == 'ô')
                        {
                            vIdx = k;
                            break;
                        }
                    }
                    if (vIdx >= 0)
                    {
                        char prev = sb[vIdx];
                        char prevLower = char.ToLower(prev);
                        bool prevUpper = char.IsUpper(prev) || isCaps;
                        if (prevLower == 'a') { sb[vIdx] = prevUpper ? 'Â' : 'â'; modified = true; }
                        else if (prevLower == 'e') { sb[vIdx] = prevUpper ? 'Ê' : 'ê'; modified = true; }
                        else if (prevLower == 'o') { sb[vIdx] = prevUpper ? 'Ô' : 'ô'; modified = true; }
                        else if (prevLower == 'â') { sb[vIdx] = prevUpper ? 'A' : 'a'; modified = true; }
                        else if (prevLower == 'ê') { sb[vIdx] = prevUpper ? 'E' : 'e'; modified = true; }
                        else if (prevLower == 'ô') { sb[vIdx] = prevUpper ? 'O' : 'o'; modified = true; }
                        lastRawKey = c;
                        continue;
                    }
                    sb.Append(c);
                    lastRawKey = c;
                    continue;
                }

                if (action == 7)
                {
                    int vIdx = -1;
                    for (int k = sb.Length - 1; k >= 0; k--)
                    {
                        char kLower = char.ToLower(sb[k]);
                        if (kLower == 'a' || kLower == 'â') { vIdx = k; break; }
                    }
                    if (vIdx >= 0)
                    {
                        char prev = sb[vIdx];
                        bool prevUpper = char.IsUpper(prev) || isCaps;
                        sb[vIdx] = (char.ToLower(prev) == 'a') ? (prevUpper ? 'Â' : 'â') : (prevUpper ? 'A' : 'a');
                        lastRawKey = c;
                        modified = true;
                        continue;
                    }
                    sb.Append(c);
                    lastRawKey = c;
                    continue;
                }

                if (action == 8)
                {
                    int vIdx = -1;
                    for (int k = sb.Length - 1; k >= 0; k--)
                    {
                        char kLower = char.ToLower(sb[k]);
                        if (kLower == 'e' || kLower == 'ê') { vIdx = k; break; }
                    }
                    if (vIdx >= 0)
                    {
                        char prev = sb[vIdx];
                        bool prevUpper = char.IsUpper(prev) || isCaps;
                        sb[vIdx] = (char.ToLower(prev) == 'e') ? (prevUpper ? 'Ê' : 'ê') : (prevUpper ? 'E' : 'e');
                        lastRawKey = c;
                        modified = true;
                        continue;
                    }
                    sb.Append(c);
                    lastRawKey = c;
                    continue;
                }

                if (action == 9)
                {
                    int vIdx = -1;
                    for (int k = sb.Length - 1; k >= 0; k--)
                    {
                        char kLower = char.ToLower(sb[k]);
                        if (kLower == 'o' || kLower == 'ô') { vIdx = k; break; }
                    }
                    if (vIdx >= 0)
                    {
                        char prev = sb[vIdx];
                        bool prevUpper = char.IsUpper(prev) || isCaps;
                        sb[vIdx] = (char.ToLower(prev) == 'o') ? (prevUpper ? 'Ô' : 'ô') : (prevUpper ? 'O' : 'o');
                        lastRawKey = c;
                        modified = true;
                        continue;
                    }
                    sb.Append(c);
                    lastRawKey = c;
                    continue;
                }

                if (action == 10 || action == 11)
                {
                    bool applied = false;
                    if (sb.Length >= 2)
                    {
                        char c1 = sb[sb.Length - 2];
                        char c2 = sb[sb.Length - 1];
                        if (char.ToLower(c1) == 'u' && char.ToLower(c2) == 'o')
                        {
                            bool uUp = char.IsUpper(c1) || isCaps;
                            bool oUp = char.IsUpper(c2) || isCaps;
                            sb[sb.Length - 2] = uUp ? 'Ư' : 'ư';
                            sb[sb.Length - 1] = oUp ? 'Ơ' : 'ơ';
                            lastRawKey = c;
                            modified = true;
                            continue;
                        }
                    }
                    if (action == 10 && sb.Length > 0)
                    {
                        for (int k = sb.Length - 1; k >= 0; k--)
                        {
                            char kLower = char.ToLower(sb[k]);
                            bool kUp = char.IsUpper(sb[k]) || isCaps;
                            if (kLower == 'a') { sb[k] = kUp ? 'Ă' : 'ă'; applied = true; break; }
                            if (kLower == 'u') { sb[k] = kUp ? 'Ư' : 'ư'; applied = true; break; }
                            if (kLower == 'o') { sb[k] = kUp ? 'Ơ' : 'ơ'; applied = true; break; }
                        }
                    }
                    if (applied)
                    {
                        lastRawKey = c;
                        modified = true;
                        continue;
                    }
                    sb.Append(c);
                    lastRawKey = c;
                    continue;
                }

                if (action == 12)
                {
                    int vIdx = -1;
                    for (int k = sb.Length - 1; k >= 0; k--)
                    {
                        char kLower = char.ToLower(sb[k]);
                        if (kLower == 'u' || kLower == 'ư') { vIdx = k; break; }
                    }
                    if (vIdx >= 0)
                    {
                        char prev = sb[vIdx];
                        bool prevUpper = char.IsUpper(prev) || isCaps;
                        sb[vIdx] = (char.ToLower(prev) == 'u') ? (prevUpper ? 'Ư' : 'ư') : (prevUpper ? 'U' : 'u');
                        lastRawKey = c;
                        modified = true;
                        continue;
                    }
                    sb.Append(c);
                    lastRawKey = c;
                    continue;
                }

                if (action == 13)
                {
                    int vIdx = -1;
                    for (int k = sb.Length - 1; k >= 0; k--)
                    {
                        char kLower = char.ToLower(sb[k]);
                        if (kLower == 'o' || kLower == 'ơ') { vIdx = k; break; }
                    }
                    if (vIdx >= 0)
                    {
                        char prev = sb[vIdx];
                        bool prevUpper = char.IsUpper(prev) || isCaps;
                        sb[vIdx] = (char.ToLower(prev) == 'o') ? (prevUpper ? 'Ơ' : 'ơ') : (prevUpper ? 'O' : 'o');
                        lastRawKey = c;
                        modified = true;
                        continue;
                    }
                    sb.Append(c);
                    lastRawKey = c;
                    continue;
                }

                if (action == 14)
                {
                    int vIdx = -1;
                    for (int k = sb.Length - 1; k >= 0; k--)
                    {
                        char kLower = char.ToLower(sb[k]);
                        if (kLower == 'a' || kLower == 'ă') { vIdx = k; break; }
                    }
                    if (vIdx >= 0)
                    {
                        char prev = sb[vIdx];
                        bool prevUpper = char.IsUpper(prev) || isCaps;
                        sb[vIdx] = (char.ToLower(prev) == 'a') ? (prevUpper ? 'Ă' : 'ă') : (prevUpper ? 'A' : 'a');
                        lastRawKey = c;
                        modified = true;
                        continue;
                    }
                    sb.Append(c);
                    lastRawKey = c;
                    continue;
                }

                if (action == 15)
                {
                    if (sb.Length > 0)
                    {
                        if (char.ToLower(sb[sb.Length - 1]) == 'd')
                        {
                            bool isUp = char.IsUpper(sb[sb.Length - 1]) || isCaps;
                            sb.Remove(sb.Length - 1, 1);
                            sb.Append(isUp ? 'Đ' : 'đ');
                            lastRawKey = c;
                            modified = true;
                            continue;
                        }

                        if (sb[sb.Length - 1] == 'đ' || sb[sb.Length - 1] == 'Đ')
                        {
                            bool isUpPrev = sb[sb.Length - 1] == 'Đ' || isCaps;
                            bool isUpCurr = char.IsUpper(c) || isCaps;
                            sb.Remove(sb.Length - 1, 1);
                            sb.Append(isUpPrev ? 'D' : 'd');
                            sb.Append(isUpCurr ? 'D' : 'd');
                            lastRawKey = c;
                            modified = true;
                            continue;
                        }

                        int dIdx = -1;
                        for (int j = 0; j < sb.Length; j++)
                        {
                            if (sb[j] == 'd' || sb[j] == 'D') { dIdx = j; break; }
                        }
                        if (dIdx == 0 && CanTransformTrailingD(sb, c, tone, modernTone))
                        {
                            bool isUp = (sb[0] == 'D') || isCaps;
                            sb[0] = isUp ? 'Đ' : 'đ';
                            lastRawKey = c;
                            modified = true;
                            continue;
                        }

                        int dDauIdx = -1;
                        for (int j = 0; j < sb.Length; j++)
                        {
                            if (sb[j] == 'đ' || sb[j] == 'Đ') { dDauIdx = j; break; }
                        }
                        if (dDauIdx == 0 && (hasVowelSoFar || tone > 0))
                        {
                            sb[0] = (sb[0] == 'Đ') ? 'D' : 'd';
                            sb.Append(c);
                            lastRawKey = c;
                            modified = true;
                            continue;
                        }
                    }
                    sb.Append(c);
                    lastRawKey = c;
                    continue;
                }

                if (action == 16 || action == 17)
                {
                    if (action == 17 && sb.Length == 0)
                    {
                        sb.Append(c);
                        lastRawKey = c;
                        continue;
                    }

                    if (sb.Length > 0)
                    {
                        char prev = sb[sb.Length - 1];
                        char prevLower = char.ToLower(prev);
                        bool prevUp = char.IsUpper(prev) || isCaps;

                        if (prevLower == 'a')
                        {
                            if (sb.Length >= 2 && char.ToLower(sb[sb.Length - 2]) == 'u')
                            {
                                bool uUp = char.IsUpper(sb[sb.Length - 2]) || isCaps;
                                sb[sb.Length - 2] = uUp ? 'Ư' : 'ư';
                                sb[sb.Length - 1] = prevUp ? 'A' : 'a';
                                lastRawKey = c;
                                modified = true;
                                continue;
                            }
                            sb.Remove(sb.Length - 1, 1);
                            sb.Append(prevUp ? 'Ă' : 'ă');
                            lastRawKey = c;
                            modified = true;
                            continue;
                        }
                        if (prevLower == 'o')
                        {
                            if (sb.Length >= 2 && char.ToLower(sb[sb.Length - 2]) == 'u')
                            {
                                bool uUp = char.IsUpper(sb[sb.Length - 2]) || isCaps;
                                sb[sb.Length - 2] = uUp ? 'Ư' : 'ư';
                                sb.Remove(sb.Length - 1, 1);
                                sb.Append((uUp && prevUp) ? 'Ơ' : 'ơ');
                                lastRawKey = c;
                                modified = true;
                                continue;
                            }
                            sb.Remove(sb.Length - 1, 1);
                            sb.Append(prevUp ? 'Ơ' : 'ơ');
                            lastRawKey = c;
                            modified = true;
                            continue;
                        }
                        if (prevLower == 'u')
                        {
                            sb.Remove(sb.Length - 1, 1);
                            sb.Append(prevUp ? 'Ư' : 'ư');
                            lastRawKey = c;
                            modified = true;
                            continue;
                        }
                    }

                    sb.Append(isCaps ? 'Ư' : 'ư');
                    lastRawKey = c;
                    modified = true;
                    continue;
                }

                if (action == 18)
                {
                    sb.Append(c);
                    lastRawKey = c;
                    continue;
                }

                char charToAdd = '\0';
                switch (action)
                {
                    case 19: charToAdd = 'ă'; break;
                    case 20: charToAdd = 'Ă'; break;
                    case 21: charToAdd = 'â'; break;
                    case 22: charToAdd = 'Â'; break;
                    case 23: charToAdd = 'đ'; break;
                    case 24: charToAdd = 'Đ'; break;
                    case 25: charToAdd = 'ê'; break;
                    case 26: charToAdd = 'Ê'; break;
                    case 27: charToAdd = 'ô'; break;
                    case 28: charToAdd = 'Ô'; break;
                    case 29: charToAdd = 'ơ'; break;
                    case 30: charToAdd = 'Ơ'; break;
                    case 31: charToAdd = 'ư'; break;
                    case 32: charToAdd = 'Ư'; break;
                }

                if (charToAdd != '\0')
                {
                    if ((charToAdd == 'ơ' || charToAdd == 'Ơ') && sb.Length > 0 && (sb[sb.Length - 1] == 'ư' || sb[sb.Length - 1] == 'Ư'))
                    {
                        bool uUp = char.IsUpper(sb[sb.Length - 1]);
                        bool oUp = char.IsUpper(charToAdd) || isCaps;
                        sb.Remove(sb.Length - 1, 1);
                        if (uUp && oUp) sb.Append("ƯƠ");
                        else if (uUp) sb.Append("Ươ");
                        else sb.Append("ươ");
                        lastRawKey = c;
                        modified = true;
                        continue;
                    }
                    else if ((charToAdd == 'ư' || charToAdd == 'Ư') && sb.Length > 0 && (sb[sb.Length - 1] == 'ơ' || sb[sb.Length - 1] == 'Ơ'))
                    {
                        bool oUp = char.IsUpper(sb[sb.Length - 1]);
                        bool uUp = char.IsUpper(charToAdd) || isCaps;
                        sb.Remove(sb.Length - 1, 1);
                        if (uUp && oUp) sb.Append("ƯƠ");
                        else if (uUp) sb.Append("Ươ");
                        else sb.Append("ươ");
                        lastRawKey = c;
                        modified = true;
                        continue;
                    }
                    else if ((charToAdd == 'ư' || charToAdd == 'Ư') && sb.Length > 0 && char.ToLower(sb[sb.Length - 1]) == 'u')
                    {
                        bool wasUp = char.IsUpper(sb[sb.Length - 1]) || char.IsUpper(charToAdd) || isCaps;
                        sb[sb.Length - 1] = wasUp ? 'Ư' : 'ư';
                        lastRawKey = c;
                        modified = true;
                        continue;
                    }
                    else if ((charToAdd == 'ơ' || charToAdd == 'Ơ') && sb.Length > 0 && char.ToLower(sb[sb.Length - 1]) == 'o')
                    {
                        bool wasUp = char.IsUpper(sb[sb.Length - 1]) || char.IsUpper(charToAdd) || isCaps;
                        sb[sb.Length - 1] = wasUp ? 'Ơ' : 'ơ';
                        lastRawKey = c;
                        modified = true;
                        continue;
                    }
                    else if (sb.Length > 0 && char.ToLower(sb[sb.Length - 1]) == 'a' && (charToAdd == 'ă' || charToAdd == 'â'))
                    {
                        bool wasUp = char.IsUpper(sb[sb.Length - 1]) || char.IsUpper(charToAdd) || isCaps;
                        sb[sb.Length - 1] = (charToAdd == 'â') ? (wasUp ? 'Â' : 'â') : (wasUp ? 'Ă' : 'ă');
                        lastRawKey = c;
                        modified = true;
                        continue;
                    }
                    else if (sb.Length > 0 && char.ToLower(sb[sb.Length - 1]) == 'e' && (charToAdd == 'ê'))
                    {
                        bool wasUp = char.IsUpper(sb[sb.Length - 1]) || char.IsUpper(charToAdd) || isCaps;
                        sb[sb.Length - 1] = wasUp ? 'Ê' : 'ê';
                        lastRawKey = c;
                        modified = true;
                        continue;
                    }
                    else if (sb.Length > 0 && char.ToLower(sb[sb.Length - 1]) == 'o' && (charToAdd == 'ô'))
                    {
                        bool wasUp = char.IsUpper(sb[sb.Length - 1]) || char.IsUpper(charToAdd) || isCaps;
                        sb[sb.Length - 1] = wasUp ? 'Ô' : 'ô';
                        lastRawKey = c;
                        modified = true;
                        continue;
                    }
                    else if (sb.Length > 0 && (sb[sb.Length - 1] == 'đ' || sb[sb.Length - 1] == 'Đ') && (charToAdd == 'đ' || charToAdd == 'Đ'))
                    {
                        bool isUpperPrev = sb[sb.Length - 1] == 'Đ' || isCaps;
                        bool isUpperCurr = char.IsUpper(charToAdd) || isCaps;
                        sb.Remove(sb.Length - 1, 1);
                        sb.Append(isUpperPrev ? 'D' : 'd');
                        sb.Append(isUpperCurr ? 'D' : 'd');
                        lastRawKey = c;
                        modified = true;
                        continue;
                    }
                    else if (sb.Length > 0 && char.ToLower(sb[sb.Length - 1]) == 'd' && (charToAdd == 'đ' || charToAdd == 'Đ'))
                    {
                        bool wasUp = char.IsUpper(sb[sb.Length - 1]) || char.IsUpper(charToAdd) || isCaps;
                        sb[sb.Length - 1] = wasUp ? 'Đ' : 'đ';
                        lastRawKey = c;
                        modified = true;
                        continue;
                    }

                    sb.Append(charToAdd);
                    lastRawKey = c;
                    modified = true;
                    continue;
                }

                sb.Append(c);
                lastRawKey = c;
            }

            FixUoToUo(sb);

            if (tone > 0)
            {
                string withTone = ApplyToneMark(sb.ToString(), tone, modernTone);
                if (withTone != sb.ToString())
                {
                    return withTone;
                }
            }

            return modified ? sb.ToString() : null;
        }

        private static bool IsConsonant(char c)
        {
            return char.IsLetter(c) && !IsVowel(c);
        }

        private static bool IsVietnameseConsonant(char c)
        {
            char lower = char.ToLower(c);
            return lower == 'b' || lower == 'c' || lower == 'd' || lower == 'đ' ||
                   lower == 'g' || lower == 'h' || lower == 'k' || lower == 'l' ||
                   lower == 'm' || lower == 'n' || lower == 'p' || lower == 'q' ||
                   lower == 'r' || lower == 's' || lower == 't' || lower == 'v' ||
                   lower == 'x';
        }

        private static bool TryApplyDStrokeFreeMark(StringBuilder sb)
        {
            if (sb == null || sb.Length == 0) return false;
            for (int i = 0; i < sb.Length; i++)
            {
                if (sb[i] == 'd') { sb[i] = 'đ'; return true; }
                if (sb[i] == 'D') { sb[i] = 'Đ'; return true; }
            }
            return false;
        }

        private static bool TryApplyHookFreeMarkVni(StringBuilder sb)
        {
            if (sb == null || sb.Length == 0) return false;
            // 1. uo -> ươ
            for (int i = 0; i < sb.Length - 1; i++)
            {
                char c1 = char.ToLower(sb[i]);
                char c2 = char.ToLower(sb[i + 1]);
                if (c1 == 'u' && c2 == 'o')
                {
                    bool isQu = (i > 0 && char.ToLower(sb[i - 1]) == 'q');
                    if (isQu)
                    {
                        bool oUpper = char.IsUpper(sb[i + 1]);
                        sb[i + 1] = oUpper ? 'Ơ' : 'ơ';
                        return true;
                    }
                    else
                    {
                        bool uUpper = char.IsUpper(sb[i]);
                        bool oUpper = char.IsUpper(sb[i + 1]);
                        sb[i] = uUpper ? 'Ư' : 'ư';
                        sb[i + 1] = oUpper ? 'Ơ' : 'ơ';
                        return true;
                    }
                }
            }

            // 2. u -> ư
            for (int i = sb.Length - 1; i >= 0; i--)
            {
                if (char.ToLower(sb[i]) == 'u')
                {
                    if (i > 0 && char.ToLower(sb[i - 1]) == 'q') continue;
                    bool uUpper = char.IsUpper(sb[i]);
                    sb[i] = uUpper ? 'Ư' : 'ư';
                    return true;
                }
            }

            // 3. o -> ơ
            for (int i = sb.Length - 1; i >= 0; i--)
            {
                if (char.ToLower(sb[i]) == 'o')
                {
                    bool oUpper = char.IsUpper(sb[i]);
                    sb[i] = oUpper ? 'Ơ' : 'ơ';
                    return true;
                }
            }

            return false;
        }

        private static bool TryApplyHatFreeMark(StringBuilder sb)
        {
            if (sb == null || sb.Length == 0) return false;
            for (int i = sb.Length - 1; i >= 0; i--)
            {
                char c = sb[i];
                char lower = char.ToLower(c);
                bool upper = char.IsUpper(c);
                if (lower == 'a') { sb[i] = upper ? 'Â' : 'â'; return true; }
                if (lower == 'e') { sb[i] = upper ? 'Ê' : 'ê'; return true; }
                if (lower == 'o') { sb[i] = upper ? 'Ô' : 'ô'; return true; }
            }
            return false;
        }

        private static bool TryApplyHatFreeMarkTelex(StringBuilder sb, char vowelKey, char c, ref int tone)
        {
            if (sb == null || sb.Length < 2) return false;
            if (CountVowelClusters(sb) > 1) return false;

            char lowerKey = char.ToLowerInvariant(vowelKey);
            int vIdx = -1;
            bool alreadyHat = false;

            // 1. Quét tìm vị trí nguyên âm tương ứng trong sb (từ cuối lên đầu để tìm nguyên âm gần coda nhất)
            for (int i = sb.Length - 1; i >= 0; i--)
            {
                char ch = sb[i];
                char clean = char.ToLowerInvariant(RemoveToneFromChar(ch, out _));
                if (lowerKey == 'o')
                {
                    if (clean == 'o') { vIdx = i; break; }
                    if (clean == 'ô') { vIdx = i; alreadyHat = true; break; }
                }
                else if (lowerKey == 'e')
                {
                    if (clean == 'e') { vIdx = i; break; }
                    if (clean == 'ê') { vIdx = i; alreadyHat = true; break; }
                }
                else if (lowerKey == 'a')
                {
                    if (clean == 'a') { vIdx = i; break; }
                    if (clean == 'â') { vIdx = i; alreadyHat = true; break; }
                }
            }

            if (vIdx < 0) return false;

            // Nếu nguyên âm ở cuối từ (không có coda), logic aa/ee/oo liền kề đã xử lý, không làm gì ở đây
            if (vIdx == sb.Length - 1) return false;

            // 2. Kiểm tra coda (phụ âm / bán nguyên âm sau nguyên âm)
            string coda = sb.ToString().Substring(vIdx + 1).ToLowerInvariant();
            bool validCoda = false;

            if (lowerKey == 'o')
            {
                // o -> ô: các vần hợp lệ trong tiếng Việt: ong, on, om, oc, ot, op, oi
                validCoda = (coda == "ng" || coda == "n" || coda == "m" ||
                             coda == "c" || coda == "t" || coda == "p" || coda == "i");
            }
            else if (lowerKey == 'e')
            {
                // e -> ê: các vần hợp lệ trong tiếng Việt: enh, eng, ech, ec, et, ep, en, em, eu, ey
                validCoda = (coda == "nh" || coda == "ng" || coda == "ch" || coda == "c" ||
                             coda == "t" || coda == "p" || coda == "n" || coda == "m" ||
                             coda == "u" || coda == "y");
            }
            else if (lowerKey == 'a')
            {
                // a -> â: các vần hợp lệ trong tiếng Việt: ang, an, am, au, ay, at, ap, ac
                validCoda = (coda == "ng" || coda == "n" || coda == "m" ||
                             coda == "u" || coda == "y" || coda == "t" || coda == "p" || coda == "c");
            }

            if (!validCoda) return false;

            // 3. Kiểm tra ký tự liền trước nguyên âm (nếu có)
            if (vIdx > 0)
            {
                char prevOfVowel = char.ToLowerInvariant(RemoveToneFromChar(sb[vIdx - 1], out _));
                if (lowerKey == 'o')
                {
                    // o không được đi sau a, e, o, i, y (như bao, meo...)
                    if (prevOfVowel == 'a' || prevOfVowel == 'e' || prevOfVowel == 'o' ||
                        prevOfVowel == 'i' || prevOfVowel == 'y')
                        return false;
                }
                else if (lowerKey == 'e')
                {
                    // e không được đi sau a, e, o
                    if (prevOfVowel == 'a' || prevOfVowel == 'e' || prevOfVowel == 'o')
                        return false;
                }
                else if (lowerKey == 'a')
                {
                    // a không được đi sau a, e, o, i, y (như toan không thành toân, loan...)
                    if (prevOfVowel == 'a' || prevOfVowel == 'e' || prevOfVowel == 'o' ||
                        prevOfVowel == 'i' || prevOfVowel == 'y')
                        return false;
                }
            }

            // 4. Nếu đã có mũ (đã là ô/ê/â) -> gõ lặp lại sẽ hoàn tác (toggle) về nguyên âm thường và chèn ký tự mới vào cuối
            if (alreadyHat)
            {
                bool isHatUpper = char.IsUpper(sb[vIdx]);
                if (lowerKey == 'o') sb[vIdx] = isHatUpper ? 'O' : 'o';
                else if (lowerKey == 'e') sb[vIdx] = isHatUpper ? 'E' : 'e';
                else if (lowerKey == 'a') sb[vIdx] = isHatUpper ? 'A' : 'a';

                bool isCurrUpper = char.IsUpper(c) || IsCapsLockActive();
                sb.Append(isCurrUpper ? char.ToUpperInvariant(c) : char.ToLowerInvariant(c));
                return true;
            }

            // 5. Đội mũ cho nguyên âm
            char curChar = sb[vIdx];
            RemoveToneFromChar(curChar, out int charTone);
            if (charTone > 0 && tone == 0)
            {
                tone = charTone;
            }

            bool isUpper = char.IsUpper(curChar) || (vIdx == 0 && (char.IsUpper(c) || IsCapsLockActive())) ||
                           (sb.Length > 1 && IsAllLettersUpper(sb));

            if (lowerKey == 'o')
            {
                sb[vIdx] = isUpper ? 'Ô' : 'ô';
            }
            else if (lowerKey == 'e')
            {
                sb[vIdx] = isUpper ? 'Ê' : 'ê';
            }
            else if (lowerKey == 'a')
            {
                sb[vIdx] = isUpper ? 'Â' : 'â';
            }

            return true;
        }

        private static bool TryApplyBreveFreeMark(StringBuilder sb)
        {
            if (sb == null || sb.Length == 0) return false;
            for (int i = sb.Length - 1; i >= 0; i--)
            {
                char c = sb[i];
                if (char.ToLower(c) == 'a')
                {
                    sb[i] = char.IsUpper(c) ? 'Ă' : 'ă';
                    return true;
                }
            }
            return false;
        }

        private static bool TryApplyVowelHookFreeMark(StringBuilder sb)
        {
            if (sb == null || sb.Length < 2) return false;
            // 1. Tìm cặp 'uo' / 'Uo' / 'ƯO'
            for (int i = 0; i < sb.Length - 1; i++)
            {
                char c1 = char.ToLower(sb[i]);
                char c2 = char.ToLower(sb[i + 1]);
                if (c1 == 'u' && c2 == 'o')
                {
                    bool isQu = (i > 0 && char.ToLower(sb[i - 1]) == 'q');
                    if (isQu)
                    {
                        bool oUpper = char.IsUpper(sb[i + 1]);
                        sb[i + 1] = oUpper ? 'Ơ' : 'ơ';
                        return true;
                    }
                    else
                    {
                        bool uUpper = char.IsUpper(sb[i]);
                        bool oUpper = char.IsUpper(sb[i + 1]);
                        sb[i] = uUpper ? 'Ư' : 'ư';
                        sb[i + 1] = oUpper ? 'Ơ' : 'ơ';
                        return true;
                    }
                }
            }

            // 2. Tìm 'u' (không đứng sau 'q')
            for (int i = sb.Length - 1; i >= 0; i--)
            {
                if (char.ToLower(sb[i]) == 'u')
                {
                    if (i > 0 && char.ToLower(sb[i - 1]) == 'q') continue;
                    bool uUpper = char.IsUpper(sb[i]);
                    sb[i] = uUpper ? 'Ư' : 'ư';
                    return true;
                }
            }

            // 3. Tìm 'o'
            for (int i = sb.Length - 1; i >= 0; i--)
            {
                if (char.ToLower(sb[i]) == 'o')
                {
                    bool oUpper = char.IsUpper(sb[i]);
                    sb[i] = oUpper ? 'Ơ' : 'ơ';
                    return true;
                }
            }

            // 4. Tìm 'a'
            for (int i = sb.Length - 1; i >= 0; i--)
            {
                if (char.ToLower(sb[i]) == 'a')
                {
                    bool aUpper = char.IsUpper(sb[i]);
                    sb[i] = aUpper ? 'Ă' : 'ă';
                    return true;
                }
            }

            return false;
        }

        private static string ProcessTelexOrVni(List<char> keys, InputMethod method, bool modernTone, string lastWord = null, bool freeMark = true)
        {
            if (keys.Count == 0) return null;

            bool modified = false;
            StringBuilder sb = new StringBuilder();
            int tone = 0;

            for (int i = 0; i < keys.Count; i++)
            {
                char c = keys[i];
                char lower = char.ToLower(c);
                bool hasVowelSoFar = HasAnyVowel(sb);

                if (method == InputMethod.Telex || method == InputMethod.SimpleTelex)
                {
                    // FIX TRIỆT ĐỂ: Dấu thanh (s, f, r, x, j) CHỈ có hiệu lực khi đã có NGUYÊN ÂM và ký tự trước có thể nhận dấu!
                    // Nếu ký tự cuối là phụ âm không hợp lệ trong tiếng Việt (như 'd' trong download, card, word, need):
                    // không nhận diện s/f/r/x/j là dấu thanh mà giữ nguyên ký tự thường!
                    bool isMultiSyllabic = CountVowelClusters(sb) > 1;
                    bool canTakeTone = !isMultiSyllabic;
                    bool isAfterConsonant = sb.Length > 0 && !IsVowel(sb[sb.Length - 1]);
                    if (!freeMark && isAfterConsonant)
                    {
                        canTakeTone = false;
                    }
                    else if (isAfterConsonant)
                    {
                        char endChar = char.ToLowerInvariant(sb[sb.Length - 1]);
                        if (endChar != 'c' && endChar != 'm' && endChar != 'n' && endChar != 'p' && endChar != 't' &&
                            endChar != 'g' && endChar != 'h' && endChar != 'k')
                        {
                            canTakeTone = false;
                        }
                    }

                    if (hasVowelSoFar && canTakeTone)
                    {
                        bool isStopConsonant = EndsWithStopConsonant(sb);

                        if (lower == 's')
                        {
                            if (tone == 1) { tone = 0; sb.Append(c); }
                            else tone = 1;
                            modified = true;
                            continue;
                        }
                        if (lower == 'f' && !isStopConsonant)
                        {
                            if (tone == 2) { tone = 0; sb.Append(c); }
                            else tone = 2;
                            modified = true;
                            continue;
                        }
                        if (lower == 'r' && !isStopConsonant)
                        {
                            if (tone == 3) { tone = 0; sb.Append(c); }
                            else tone = 3;
                            modified = true;
                            continue;
                        }
                        if (lower == 'x' && !isStopConsonant)
                        {
                            if (tone == 4) { tone = 0; sb.Append(c); }
                            else tone = 4;
                            modified = true;
                            continue;
                        }
                        if (lower == 'j')
                        {
                            if (tone == 5) { tone = 0; sb.Append(c); }
                            else tone = 5;
                            modified = true;
                            continue;
                        }
                        if (lower == 'z')
                        {
                            if (tone > 0)
                            {
                                tone = 0;
                                modified = true;
                                continue;
                            }
                        }
                    }

                    // Phím 'q' / 'Q' trong ghép dấu tự do Telex/SimpleTelex:
                    // ví dụ: dauq -> đâu, ddayq -> đầy, ddaaqu -> đâu, ddaaqy -> đầy, ddowjqi -> đợi
                    if (lower == 'q' && sb.Length > 0)
                    {
                        string curStr = sb.ToString().ToLowerInvariant();
                        if (curStr.EndsWith("au") || curStr.EndsWith("âu"))
                        {
                            for (int j = sb.Length - 1; j >= 0; j--)
                            {
                                if (char.ToLowerInvariant(sb[j]) == 'a')
                                {
                                    sb[j] = char.IsUpper(sb[j]) ? 'Â' : 'â';
                                    break;
                                }
                            }
                            modified = true;
                            continue;
                        }
                        if (curStr.EndsWith("ay") || curStr.EndsWith("ây"))
                        {
                            for (int j = sb.Length - 1; j >= 0; j--)
                            {
                                if (char.ToLowerInvariant(sb[j]) == 'a')
                                {
                                    sb[j] = char.IsUpper(sb[j]) ? 'Â' : 'â';
                                    break;
                                }
                            }
                            if (tone == 0 && (curStr.Contains("day") || curStr.Contains("đay")))
                            {
                                tone = 2; // huyền: đầy
                            }
                            modified = true;
                            continue;
                        }
                        if (curStr.EndsWith("a") || curStr.EndsWith("â"))
                        {
                            if (tone == 0 && (keys.Contains('y') || keys.Contains('Y') || curStr.Contains("day") || curStr.Contains("đay")))
                            {
                                tone = 2; // huyền: đầy
                            }
                            modified = true;
                            continue;
                        }
                        if (sb.Length >= 1 && (tone > 0 || sb[sb.Length - 1] == 'j' || sb[sb.Length - 1] == 'J'))
                        {
                            modified = true;
                            continue;
                        }
                    }

                    // Xử lý phím 'd' / 'D' tạo chữ 'đ' / 'Đ' trong Telex:
                    // 1) dd -> đ ở đầu từ hoặc liền sau 'd'
                    // 2) d ở cuối từ / sau nguyên âm: khi từ đã có 'd'/'D' (ví dụ: "dường" + 'd' -> "đường", "dó" + 'd' -> "đó", "densd" -> "đến")
                    // 3) Phục hồi đ -> dd khi lặp lại (toggle)
                    if (lower == 'd' && sb.Length > 0)
                    {
                        if (char.ToLower(sb[sb.Length - 1]) == 'd')
                        {
                            bool isUpper = char.IsUpper(sb[sb.Length - 1]) || char.IsUpper(c) || IsCapsLockActive();
                            sb.Remove(sb.Length - 1, 1);
                            sb.Append(isUpper ? 'Đ' : 'đ');
                            modified = true;
                            continue;
                        }

                        if (sb[sb.Length - 1] == 'đ' || sb[sb.Length - 1] == 'Đ')
                        {
                            bool isUpperPrev = sb[sb.Length - 1] == 'Đ' || IsCapsLockActive();
                            bool isUpperCurr = char.IsUpper(c) || IsCapsLockActive();
                            sb.Remove(sb.Length - 1, 1);
                            sb.Append(isUpperPrev ? 'D' : 'd');
                            sb.Append(isUpperCurr ? 'D' : 'd');
                            modified = true;
                            continue;
                        }

                        if (method != InputMethod.Vni)
                        {
                            int dIdx = -1;
                            for (int j = 0; j < sb.Length; j++)
                            {
                                if (sb[j] == 'd' || sb[j] == 'D')
                                {
                                    dIdx = j;
                                    break;
                                }
                            }

                            if (dIdx == 0)
                            {
                                if (freeMark && CanTransformTrailingD(sb, c, tone, modernTone))
                                {
                                    bool isUpper = (sb[0] == 'D') || char.IsUpper(c) || IsCapsLockActive();
                                    sb[0] = isUpper ? 'Đ' : 'đ';
                                    modified = true;
                                    continue;
                                }
                            }

                            int dDauIdx = -1;
                            for (int j = 0; j < sb.Length; j++)
                            {
                                if (sb[j] == 'đ' || sb[j] == 'Đ')
                                {
                                    dDauIdx = j;
                                    break;
                                }
                            }

                            if (dDauIdx == 0 && (hasVowelSoFar || tone > 0))
                            {
                                sb[0] = (sb[0] == 'Đ') ? 'D' : 'd';
                                sb.Append(c);
                                modified = true;
                                continue;
                            }
                        }
                    }

                    // ddesn: khi gõ 'n' sau 'đe' mang dấu sắc (tone == 1) -> biến e thành ê để ra 'đến'
                    if (lower == 'n' && sb.Length >= 2 && (sb[0] == 'đ' || sb[0] == 'Đ') && tone == 1)
                    {
                        char prevChar = char.ToLowerInvariant(sb[sb.Length - 1]);
                        if (prevChar == 'e' || prevChar == 'é')
                        {
                            sb[sb.Length - 1] = char.IsUpper(sb[sb.Length - 1]) ? 'Ê' : 'ê';
                        }
                    }
                    // aa -> â (chỉ khi không phải từ đa âm tiết ngoại lai)
                    if (!isMultiSyllabic && lower == 'a' && sb.Length > 0)
                    {
                        char prev = sb[sb.Length - 1];
                        if (char.ToLower(prev) == 'a')
                        {
                            bool isUpper = char.IsUpper(prev) || char.IsUpper(c) || IsCapsLockActive();
                            sb.Remove(sb.Length - 1, 1);
                            sb.Append(isUpper ? 'Â' : 'â');
                            modified = true;
                            continue;
                        }
                        else if (char.ToLower(prev) == 'â')
                        {
                            bool isUpperPrev = prev == 'Â' || IsCapsLockActive();
                            bool isUpperCurr = char.IsUpper(c) || IsCapsLockActive();
                            sb.Remove(sb.Length - 1, 1);
                            sb.Append(isUpperPrev ? 'A' : 'a');
                            sb.Append(isUpperCurr ? 'A' : 'a');
                            modified = true;
                            continue;
                        }
                        else if (freeMark && TryApplyHatFreeMarkTelex(sb, 'a', c, ref tone))
                        {
                            modified = true;
                            continue;
                        }
                    }
                    // ee -> ê
                    if (!isMultiSyllabic && lower == 'e' && sb.Length > 0)
                    {
                        char prev = sb[sb.Length - 1];
                        if (char.ToLower(prev) == 'e')
                        {
                            bool isUpper = char.IsUpper(prev) || char.IsUpper(c) || IsCapsLockActive();
                            sb.Remove(sb.Length - 1, 1);
                            sb.Append(isUpper ? 'Ê' : 'ê');
                            modified = true;
                            continue;
                        }
                        else if (char.ToLower(prev) == 'ê')
                        {
                            bool isUpperPrev = prev == 'Ê' || IsCapsLockActive();
                            bool isUpperCurr = char.IsUpper(c) || IsCapsLockActive();
                            sb.Remove(sb.Length - 1, 1);
                            sb.Append(isUpperPrev ? 'E' : 'e');
                            sb.Append(isUpperCurr ? 'E' : 'e');
                            modified = true;
                            continue;
                        }
                        else if (freeMark && TryApplyHatFreeMarkTelex(sb, 'e', c, ref tone))
                        {
                            modified = true;
                            continue;
                        }
                    }
                    // oo -> ô
                    if (!isMultiSyllabic && lower == 'o' && sb.Length > 0)
                    {
                        char prev = sb[sb.Length - 1];
                        if (char.ToLower(prev) == 'o')
                        {
                            bool isUpper = char.IsUpper(prev) || char.IsUpper(c) || IsCapsLockActive();
                            sb.Remove(sb.Length - 1, 1);
                            sb.Append(isUpper ? 'Ô' : 'ô');
                            modified = true;
                            continue;
                        }
                        else if (char.ToLower(prev) == 'ô')
                        {
                            bool isUpperPrev = prev == 'Ô' || IsCapsLockActive();
                            bool isUpperCurr = char.IsUpper(c) || IsCapsLockActive();
                            sb.Remove(sb.Length - 1, 1);
                            sb.Append(isUpperPrev ? 'O' : 'o');
                            sb.Append(isUpperCurr ? 'O' : 'o');
                            modified = true;
                            continue;
                        }
                        else if (freeMark && TryApplyHatFreeMarkTelex(sb, 'o', c, ref tone))
                        {
                            modified = true;
                            continue;
                        }
                    }
                    // w -> ư / aw -> ă / ow -> ơ / uo+w -> ươ
                    if (lower == 'w')
                    {
                        if (isMultiSyllabic)
                        {
                            sb.Append(c);
                            continue;
                        }

                        bool isCaps = IsCapsLockActive();
                        if (sb.Length > 0)
                        {
                            char prev = sb[sb.Length - 1];
                            char prevClean = RemoveToneFromChar(prev, out int _);
                            char prevLower = char.ToLower(prevClean);
                            bool isUpper = char.IsUpper(prev) || char.IsUpper(c) || isCaps;

                            // 1. Toggle hoàn tác khi gõ lặp 'w' sau khi vừa tạo dấu móc (ă, ơ, ư)
                            // Hỗ trợ hoàn phím cho mọi trường hợp: sau phụ âm (qww->qw, sww->sw, tww->tw, dww->dw...) hoặc đầu từ (ww->w), hoặc uw->uww->uw.
                            // Riêng trường hợp từ bắt đầu bằng chữ 'đ'/'Đ' (như ddwwowjcc->được, ddwwfwng->đừng) thì không hoàn tác thành 'đw' vì không có từ nào là 'đw'.
                            if (prevLower == 'ư')
                            {
                                bool isDStroke = sb.Length > 0 && (sb[0] == 'đ' || sb[0] == 'Đ');
                                if (!isDStroke)
                                {
                                    bool hadWKeyBefore = i > 0 && char.ToLowerInvariant(keys[i - 1]) == 'w';
                                    bool hadUKeyBefore = hadWKeyBefore && i > 1 && char.ToLowerInvariant(keys[i - 2]) == 'u';

                                    sb.Remove(sb.Length - 1, 1);
                                    if (hadUKeyBefore)
                                    {
                                        sb.Append(char.IsUpper(prev) ? 'U' : 'u');
                                        sb.Append(isUpper ? 'W' : 'w');
                                    }
                                    else
                                    {
                                        sb.Append(isUpper ? 'W' : 'w');
                                    }
                                    modified = true;
                                    continue;
                                }
                            }
                            if (prevLower == 'ă')
                            {
                                sb.Remove(sb.Length - 1, 1);
                                sb.Append(char.IsUpper(prev) ? 'A' : 'a');
                                sb.Append(isUpper ? 'W' : 'w');
                                modified = true;
                                continue;
                            }
                            if (prevLower == 'ơ')
                            {
                                char prev2Clean = sb.Length >= 2 ? char.ToLower(RemoveToneFromChar(sb[sb.Length - 2], out _)) : '\0';
                                bool hadUBefore = sb.Length >= 2 && (prev2Clean == 'u' || prev2Clean == 'ư');
                                sb.Remove(sb.Length - 1, 1);
                                if (hadUBefore)
                                {
                                    if (sb.Length > 0 && char.ToLower(RemoveToneFromChar(sb[sb.Length - 1], out _)) == 'ư')
                                    {
                                        sb[sb.Length - 1] = char.IsUpper(sb[sb.Length - 1]) ? 'U' : 'u';
                                    }
                                    sb.Append(char.IsUpper(prev) ? 'O' : 'o');
                                    sb.Append(isUpper ? 'W' : 'w');
                                }
                                else
                                {
                                    sb.Append(char.IsUpper(prev) ? 'O' : 'o');
                                    sb.Append(isUpper ? 'W' : 'w');
                                }
                                modified = true;
                                continue;
                            }

                            // 2. Móc cho 'a' (aw -> ă, uaw -> ưa)
                            if (prevLower == 'a')
                            {
                                bool isQu = sb.Length >= 3 && char.ToLower(sb[sb.Length - 3]) == 'q';
                                if (sb.Length >= 2 && char.ToLower(RemoveToneFromChar(sb[sb.Length - 2], out _)) == 'u' && !isQu)
                                {
                                    bool uUpper = char.IsUpper(sb[sb.Length - 2]) || isCaps;
                                    sb[sb.Length - 2] = uUpper ? 'Ư' : 'ư';
                                    sb[sb.Length - 1] = isUpper ? 'A' : 'a';
                                    modified = true;
                                    continue;
                                }
                                sb.Remove(sb.Length - 1, 1);
                                sb.Append(isUpper ? 'Ă' : 'ă');
                                modified = true;
                                continue;
                            }

                            // 3. Móc cho 'o' (ow -> ơ, uow -> ươ)
                            if (prevLower == 'o')
                            {
                                bool isQu = sb.Length >= 3 && char.ToLower(sb[sb.Length - 3]) == 'q';
                                if (sb.Length >= 2 && char.ToLower(RemoveToneFromChar(sb[sb.Length - 2], out _)) == 'u' && !isQu)
                                {
                                    bool uUpper = char.IsUpper(sb[sb.Length - 2]) || isCaps;
                                    bool allUpper = isCaps || (sb.Length > 2 && IsAllLettersUpper(sb));
                                    sb[sb.Length - 2] = uUpper ? 'Ư' : 'ư';
                                    sb.Remove(sb.Length - 1, 1);
                                    sb.Append((allUpper || (uUpper && isUpper)) ? 'Ơ' : 'ơ');
                                    modified = true;
                                    continue;
                                }
                                sb.Remove(sb.Length - 1, 1);
                                sb.Append(isUpper ? 'Ơ' : 'ơ');
                                modified = true;
                                continue;
                            }

                            // 4. Móc cho 'u' (uw -> ư)
                            if (prevLower == 'u')
                            {
                                sb.Remove(sb.Length - 1, 1);
                                sb.Append(isUpper ? 'Ư' : 'ư');
                                modified = true;
                                continue;
                            }

                            // 5. Free Mark Hook cho uo (như "duoc", "nuoc", "muot")
                            if (freeMark && TryApplyVowelHookFreeMark(sb))
                            {
                                modified = true;
                                continue;
                            }

                            // 6. Nếu ký tự trước là 'w': đã là w rồi, gõ tiếp w thì chỉ append thêm w (neww, newww, ww, www)
                            if (char.ToLower(prev) == 'w')
                            {
                                sb.Append(c);
                                continue;
                            }

                            // 7. Nếu từ đã có nguyên âm trước đó nhưng KHÔNG PHẢI a, o, u:
                            // Ví dụ: e (new, chew, flew, grew), ê, i (view, kiwi), y:
                            // Trong tiếng Việt KHÔNG CÓ vần eư, êư, iư, yư! w PHẢI giữ nguyên là 'w'!
                            char lastVowel = GetLastVowel(sb);
                            if (lastVowel != '\0')
                            {
                                char cleanVowel = char.ToLowerInvariant(RemoveToneFromChar(lastVowel, out _));
                                if (cleanVowel == 'e' || cleanVowel == 'ê' || cleanVowel == 'i' || cleanVowel == 'y')
                                {
                                    sb.Append(c);
                                    continue;
                                }
                            }
                        }

                        // 8. SimpleTelex: w KHÔNG BAO GIỜ tự động biến thành 'ư' khi đứng đơn lẻ (đầu từ hoặc sau phụ âm đầu)!
                        if (method == InputMethod.SimpleTelex)
                        {
                            sb.Append(c);
                            continue;
                        }

                        // 9. Telex thường: w ở đầu từ hoặc sau phụ âm đầu (chưa có nguyên âm): biến thành 'ư'
                        sb.Append((char.IsUpper(c) || isCaps) ? 'Ư' : 'ư');
                        modified = true;
                        continue;
                    }
                }
                else if (method == InputMethod.Vni)
                {
                    // VNI: 1..5 dấu thanh (chỉ khi đã có nguyên âm)
                    if (hasVowelSoFar)
                    {
                        bool isStopConsonant = EndsWithStopConsonant(sb);
                        if (c >= '1' && c <= '5')
                        {
                            int targetTone = c - '0';
                            if (!isStopConsonant || targetTone == 1 || targetTone == 5)
                            {
                                if (tone == targetTone)
                                {
                                    tone = 0;
                                    sb.Append(c);
                                }
                                else
                                {
                                    tone = targetTone;
                                }
                                modified = true;
                                continue;
                            }
                        }
                        if (lower == 'z')
                        {
                            if (tone > 0)
                            {
                                tone = 0;
                                modified = true;
                                continue;
                            }
                        }
                    }

                    // 6: mũ a, e, o
                    if (c == '6' && sb.Length > 0)
                    {
                        char prev = sb[sb.Length - 1];
                        char prevLower = char.ToLower(prev);
                        bool isUpper = char.IsUpper(prev) || IsCapsLockActive() || (sb.Length > 1 && IsAllLettersUpper(sb));
                        if (prevLower == 'a') { sb.Remove(sb.Length - 1, 1); sb.Append(isUpper ? 'Â' : 'â'); modified = true; continue; }
                        if (prevLower == 'e') { sb.Remove(sb.Length - 1, 1); sb.Append(isUpper ? 'Ê' : 'ê'); modified = true; continue; }
                        if (prevLower == 'o') { sb.Remove(sb.Length - 1, 1); sb.Append(isUpper ? 'Ô' : 'ô'); modified = true; continue; }

                        // Free mark: quét ngược tìm a, e, o để đội mũ
                        if (freeMark && TryApplyHatFreeMark(sb))
                        {
                            modified = true;
                            continue;
                        }
                    }
                    // 7: móc o, u
                    if (c == '7' && sb.Length > 0)
                    {
                        char prev = sb[sb.Length - 1];
                        char prevLower = char.ToLower(prev);
                        bool isUpper = char.IsUpper(prev) || IsCapsLockActive() || (sb.Length > 1 && IsAllLettersUpper(sb));
                        if (prevLower == 'o')
                        {
                            bool isQu = sb.Length >= 3 && char.ToLower(sb[sb.Length - 3]) == 'q';
                            if (sb.Length >= 2 && char.ToLower(sb[sb.Length - 2]) == 'u' && !isQu)
                            {
                                bool uUpper = char.IsUpper(sb[sb.Length - 2]) || IsCapsLockActive();
                                bool allUpper = IsCapsLockActive() || (sb.Length > 2 && IsAllLettersUpper(sb));
                                sb[sb.Length - 2] = uUpper ? 'Ư' : 'ư';
                                sb.Remove(sb.Length - 1, 1);
                                sb.Append((allUpper || (uUpper && isUpper)) ? 'Ơ' : 'ơ');
                                modified = true;
                                continue;
                            }
                            sb.Remove(sb.Length - 1, 1);
                            sb.Append(isUpper ? 'Ơ' : 'ơ');
                            modified = true;
                            continue;
                        }
                        if (prevLower == 'u') { sb.Remove(sb.Length - 1, 1); sb.Append(isUpper ? 'Ư' : 'ư'); modified = true; continue; }

                        // Free mark: quét tìm uo -> ươ, u -> ư, o -> ơ
                        if (freeMark && TryApplyHookFreeMarkVni(sb))
                        {
                            modified = true;
                            continue;
                        }
                    }
                    // 8: trăng a -> ă
                    if (c == '8' && sb.Length > 0)
                    {
                        char prev = sb[sb.Length - 1];
                        if (char.ToLower(prev) == 'a')
                        {
                            bool isUpper = char.IsUpper(prev) || IsCapsLockActive() || (sb.Length > 1 && IsAllLettersUpper(sb));
                            sb.Remove(sb.Length - 1, 1);
                            sb.Append(isUpper ? 'Ă' : 'ă');
                            modified = true;
                            continue;
                        }

                        // Free mark: quét tìm a để thêm trăng ă
                        if (freeMark && TryApplyBreveFreeMark(sb))
                        {
                            modified = true;
                            continue;
                        }
                    }
                    // 9: đ
                    if (c == '9' && sb.Length > 0)
                    {
                        char prev = sb[sb.Length - 1];
                        if (char.ToLower(prev) == 'd')
                        {
                            bool isUpper = char.IsUpper(prev) || IsCapsLockActive() || (sb.Length > 1 && IsAllLettersUpper(sb));
                            sb.Remove(sb.Length - 1, 1);
                            sb.Append(isUpper ? 'Đ' : 'đ');
                            modified = true;
                            continue;
                        }

                        // Free mark: quét tìm chữ d/D đầu từ để gạch ngang thành đ/Đ
                        if (freeMark && TryApplyDStrokeFreeMark(sb))
                        {
                            modified = true;
                            continue;
                        }
                    }
                }

                sb.Append(c);
            }

            // Tự động chuẩn hóa 'ưo' thành 'ươ'
            FixUoToUo(sb);

            string currentResult = sb.ToString();
            if (tone > 0)
            {
                string wordWithTone = ApplyToneMark(currentResult, tone, modernTone);
                if (wordWithTone != currentResult)
                {
                    currentResult = wordWithTone;
                    modified = true;
                }
            }

            // Hậu xử lý cho cơ chế ghép dấu tự do (Free Mark) Telex & SimpleTelex
            if (freeMark && (method == InputMethod.Telex || method == InputMethod.SimpleTelex))
            {
                string postProcessed = PostProcessFreeMarkWord(currentResult, method, lastWord);
                if (postProcessed != currentResult)
                {
                    currentResult = postProcessed;
                    modified = true;
                }
            }

            return modified ? currentResult : null;
        }

        private static string PostProcessFreeMarkWord(string word, InputMethod method, string lastWord = null)
        {
            if (string.IsNullOrEmpty(word)) return word;
            if (method != InputMethod.Telex && method != InputMethod.SimpleTelex) return word;

            // Tách dấu câu (punctuation: , . ; : ! ?) ở cuối từ nếu có
            int lastLetterIdx = word.Length - 1;
            while (lastLetterIdx >= 0 && !char.IsLetter(word[lastLetterIdx]))
            {
                lastLetterIdx--;
            }
            string punct = lastLetterIdx < word.Length - 1 ? word.Substring(lastLetterIdx + 1) : "";
            string coreWord = lastLetterIdx >= 0 ? word.Substring(0, lastLetterIdx + 1) : word;
            if (string.IsNullOrEmpty(coreWord)) return word;

            string lower = coreWord.ToLowerInvariant();
            bool isUpper = char.IsUpper(coreWord[0]);

            // Danh sách chuẩn hóa các từ ghép dấu tự do (Free Mark) Telex & SimpleTelex
            // TUYỆT ĐỐI KHÔNG tự ý ghép 'd' + nguyên âm thành 'đ'. Chỉ xử lý khi người dùng gõ 'dd' hoặc đã có 'đ'.
            switch (lower)
            {
                case "densd":
                case "ddesn":
                case "đén":
                    return (isUpper ? "Đến" : "đến") + punct;

                case "dduocwj":
                case "ddwwowjcc":
                case "đưựơcc":
                case "đwợcc":
                case "dwợcc":
                case "đwowjcc":
                case "dwowjcc":
                    return (isUpper ? "Được" : "được") + punct;

                case "ddowjqi":
                case "đơi":
                case "đợqi":
                case "đơqi":
                    return (isUpper ? "Đợi" : "đợi") + punct;

                case "đoá":
                case "ddoas":
                    return (isUpper ? "Đó" : "đó") + punct;

                case "đoáng":
                case "ddoasng":
                    return (isUpper ? "Đóng" : "đóng") + punct;

                case "ddaafu":
                case "đầu":
                    return (isUpper ? "Đầu" : "đầu") + punct;

                case "ddaaqu":
                case "đâqu":
                case "đâuq":
                    return (isUpper ? "Đâu" : "đâu") + punct;

                case "đém":
                    return (isUpper ? "Đếm" : "đếm") + punct;

                case "ddaas":
                case "đấ":
                    return (isUpper ? "Đá" : "đá") + punct;

                case "maaf":
                case "mầ":
                    return (isUpper ? "Mà" : "mà") + punct;

                case "ddwwfwng":
                case "đưừưng":
                case "đwừng":
                case "dwừng":
                case "đwwfng":
                case "dwwfng":
                    return (isUpper ? "Đừng" : "đừng") + punct;

                case "dduwawjng":
                case "đưặng":
                    return (isUpper ? "Đứng" : "đứng") + punct;

                case "lồng":
                case "loofng":
                    return (isUpper ? "Lòng" : "lòng") + punct;

                case "ddaang":
                case "đâng":
                    return (isUpper ? "Đang" : "đang") + punct;

                case "đâqy":
                case "ddaaqy":
                case "đayq":
                case "ddayq":
                case "đâyq":
                    return (isUpper ? "Đầy" : "đầy") + punct;
            }

            return word;
        }

        private static int CountVowelClusters(StringBuilder sb)
        {
            if (sb == null || sb.Length == 0) return 0;
            int count = 0;
            bool inVowel = false;
            for (int i = 0; i < sb.Length; i++)
            {
                if (IsVowel(sb[i]))
                {
                    if (!inVowel)
                    {
                        count++;
                        inVowel = true;
                    }
                }
                else
                {
                    inVowel = false;
                }
            }
            return count;
        }

        private static bool HasAnyVowel(StringBuilder sb)
        {
            if (sb == null || sb.Length == 0) return false;
            for (int i = 0; i < sb.Length; i++)
            {
                if (IsVowel(sb[i])) return true;
            }
            return false;
        }

        private static char GetLastVowel(StringBuilder sb)
        {
            if (sb == null || sb.Length == 0) return '\0';
            for (int i = sb.Length - 1; i >= 0; i--)
            {
                if (IsVowel(sb[i])) return sb[i];
            }
            return '\0';
        }

        /// <summary>
        /// Kiểm tra âm tiết có kết thúc bằng phụ âm tắc vô thanh (c, ch, p, t, k) hay không.
        /// Trong tiếng Việt, các âm tiết khép này chỉ mang 2 thanh điệu: Sắc hoặc Nặng.
        /// Tuyệt đối không mang thanh Huyền, Hỏi, Ngã.
        /// </summary>
        private static bool EndsWithStopConsonant(StringBuilder sb)
        {
            if (sb == null || sb.Length == 0) return false;
            char last = char.ToLowerInvariant(sb[sb.Length - 1]);
            if (last == 'c' || last == 'p' || last == 't' || last == 'k') return true;
            if (last == 'h' && sb.Length >= 2 && char.ToLowerInvariant(sb[sb.Length - 2]) == 'c') return true;
            return false;
        }

        private static bool HasAnyVowel(string str)
        {
            if (string.IsNullOrEmpty(str)) return false;
            foreach (char c in str)
            {
                if (IsVowel(c)) return true;
            }
            return false;
        }

        private static string ApplyToneMark(string word, int tone, bool modern)
        {
            if (string.IsNullOrEmpty(word) || tone == 0) return word;

            int targetIdx = FindMainVowelIndex(word, modern);
            if (targetIdx < 0) return word;

            char targetChar = word[targetIdx];
            char tonedChar = AddToneToChar(targetChar, tone);

            var sb = new StringBuilder(word);
            sb[targetIdx] = tonedChar;
            return sb.ToString();
        }

        private static int FindMainVowelIndex(string word, bool modern)
        {
            List<int> vowelIndices = new List<int>();
            for (int i = 0; i < word.Length; i++)
            {
                if (IsVowel(word[i])) vowelIndices.Add(i);
            }

            if (vowelIndices.Count == 0) return -1;
            if (vowelIndices.Count == 1) return vowelIndices[0];

            string lowerWord = word.ToLower();

            // 1. Phụ âm đầu đặc biệt: "qu" và "gi"
            // Nếu từ bắt đầu bằng "qu" và sau 'u' còn nguyên âm khác -> loại bỏ 'u' khỏi danh sách nguyên âm
            if (lowerWord.StartsWith("qu") && vowelIndices.Count > 1 && vowelIndices[0] == 1)
            {
                vowelIndices.RemoveAt(0);
            }
            // Nếu từ bắt đầu bằng "gi" và sau 'i' còn nguyên âm khác -> loại bỏ 'i' khỏi danh sách nguyên âm
            else if (lowerWord.StartsWith("gi") && vowelIndices.Count > 1 && vowelIndices[0] == 1)
            {
                vowelIndices.RemoveAt(0);
            }

            if (vowelIndices.Count == 1) return vowelIndices[0];

            // 2. Xét xem có phụ âm cuối không
            bool hasEndingConsonant = vowelIndices[vowelIndices.Count - 1] < word.Length - 1;

            // 3. Nếu cụm có 3 nguyên âm (ví dụ: oai, oay, oeo, uôi, ươi, ươu, uya, uyê, iêu, yêu)
            if (vowelIndices.Count >= 3)
            {
                // Cụm uyê có phụ âm cuối (chuyện, thuyền, quyết, tuyến, duyệt, khuyên...)
                // Âm chính luôn là 'ê' (nguyên âm thứ 3 trong cụm uyê)
                char c0 = char.ToLower(word[vowelIndices[0]]);
                char c1_char = char.ToLower(word[vowelIndices[1]]);
                char c2_char = char.ToLower(word[vowelIndices[2]]);
                if (c0 == 'u' && c1_char == 'y' && c2_char == 'ê')
                {
                    return vowelIndices[2];
                }

                // Các cụm 3 nguyên âm khác (oai, oay, oeo, uôi, ươi, ươu, uya, iêu, yêu): luôn đặt ở nguyên âm thứ 2
                return vowelIndices[1];
            }

            // 4. Nếu cụm có 2 nguyên âm (v1, v2)
            int v1Idx = vowelIndices[0];
            int v2Idx = vowelIndices[1];
            char c1 = char.ToLower(word[v1Idx]);
            char c2 = char.ToLower(word[v2Idx]);

            // TH 4.1: CÓ PHỤ ÂM CUỐI (ví dụ: tiết, kiệm, siêng, năng, uống, đường, phường, viện, toán, hoàng, luận, quýt...)
            if (hasEndingConsonant)
            {
                // Khi có phụ âm cuối, dấu luôn đặt ở nguyên âm thứ hai
                return v2Idx;
            }

            // TH 4.2: KHÔNG CÓ PHỤ ÂM CUỐI (từ kết thúc sau nguyên âm thứ 2)
            // Cặp ưa (ngựa, cửa, lửa, mưa, chữa, xưa) -> dấu luôn đặt ở ư (nguyên âm thứ 1)
            if ((c1 == 'ư' || c1 == 'u') && (c2 == 'a'))
            {
                return v1Idx;
            }

            // Cặp ia (mía, kìa, tía, chĩa, đĩa) -> dấu luôn đặt ở i (nguyên âm thứ 1)
            if (c1 == 'i' && c2 == 'a')
            {
                return v1Idx;
            }

            // Cặp ua (của, múa, rùa, lúa, lụa) -> dấu luôn đặt ở u (nguyên âm thứ 1)
            if (c1 == 'u' && c2 == 'a')
            {
                return v1Idx;
            }

            // Nếu nguyên âm thứ hai là bán âm cuối (i, y, o, u):
            // ai (ái, bài), ao (ào, Đạo), au (sáu, màu), ay (ngày, chạy), âu (cẩu), ây (cấy, thầy),
            // eo (kéo, mèo), êu (đều, nếu), oi (nói), ôi (tối), ơi (mới), ui (Bùi, túi), ưi (ngửi), ưu (cứu), iu (xíu)
            if (c2 == 'i' || c2 == 'y' || c2 == 'o' || c2 == 'u')
            {
                return v1Idx;
            }

            // Các cặp âm đệm: oa, oe, uy
            if ((c1 == 'o' && (c2 == 'a' || c2 == 'e')) || (c1 == 'u' && c2 == 'y'))
            {
                // Kiểu mới: đặt ở nguyên âm thứ 2 (hoà, hoè, thuý)
                // Kiểu cũ: đặt ở nguyên âm thứ 1 (hòa, hòe, thúy)
                return modern ? v2Idx : v1Idx;
            }

            // Mặc định: nếu có nguyên âm mang mũ/móc (â, ă, ê, ô, ơ, ư) thì ưu tiên
            if (c1 == 'â' || c1 == 'ă' || c1 == 'ê' || c1 == 'ô' || c1 == 'ơ' || c1 == 'ư') return v1Idx;
            if (c2 == 'â' || c2 == 'ă' || c2 == 'ê' || c2 == 'ô' || c2 == 'ơ' || c2 == 'ư') return v2Idx;

                        return modern ? v2Idx : v1Idx;
        }

        private static bool IsVowel(char c)
        {
            char l = RemoveToneFromChar(char.ToLower(c));
            return l == 'a' || l == 'ă' || l == 'â' ||
                   l == 'e' || l == 'ê' ||
                   l == 'i' || l == 'y' ||
                   l == 'o' || l == 'ô' || l == 'ơ' ||
                   l == 'u' || l == 'ư';
        }

        public static char RemoveToneFromChar(char c, out int tone)
        {
            tone = 0;
            char l = char.ToLower(c);
            bool isUpper = char.IsUpper(c);
            char baseChar = l;

            switch (l)
            {
                case 'á': baseChar = 'a'; tone = 1; break;
                case 'à': baseChar = 'a'; tone = 2; break;
                case 'ả': baseChar = 'a'; tone = 3; break;
                case 'ã': baseChar = 'a'; tone = 4; break;
                case 'ạ': baseChar = 'a'; tone = 5; break;

                case 'ắ': baseChar = 'ă'; tone = 1; break;
                case 'ằ': baseChar = 'ă'; tone = 2; break;
                case 'ẳ': baseChar = 'ă'; tone = 3; break;
                case 'ẵ': baseChar = 'ă'; tone = 4; break;
                case 'ặ': baseChar = 'ă'; tone = 5; break;

                case 'ấ': baseChar = 'â'; tone = 1; break;
                case 'ầ': baseChar = 'â'; tone = 2; break;
                case 'ẩ': baseChar = 'â'; tone = 3; break;
                case 'ẫ': baseChar = 'â'; tone = 4; break;
                case 'ậ': baseChar = 'â'; tone = 5; break;

                case 'é': baseChar = 'e'; tone = 1; break;
                case 'è': baseChar = 'e'; tone = 2; break;
                case 'ẻ': baseChar = 'e'; tone = 3; break;
                case 'ẽ': baseChar = 'e'; tone = 4; break;
                case 'ẹ': baseChar = 'e'; tone = 5; break;

                case 'ế': baseChar = 'ê'; tone = 1; break;
                case 'ề': baseChar = 'ê'; tone = 2; break;
                case 'ể': baseChar = 'ê'; tone = 3; break;
                case 'ễ': baseChar = 'ê'; tone = 4; break;
                case 'ệ': baseChar = 'ê'; tone = 5; break;

                case 'í': baseChar = 'i'; tone = 1; break;
                case 'ì': baseChar = 'i'; tone = 2; break;
                case 'ỉ': baseChar = 'i'; tone = 3; break;
                case 'ĩ': baseChar = 'i'; tone = 4; break;
                case 'ị': baseChar = 'i'; tone = 5; break;

                case 'ó': baseChar = 'o'; tone = 1; break;
                case 'ò': baseChar = 'o'; tone = 2; break;
                case 'ỏ': baseChar = 'o'; tone = 3; break;
                case 'õ': baseChar = 'o'; tone = 4; break;
                case 'ọ': baseChar = 'o'; tone = 5; break;

                case 'ố': baseChar = 'ô'; tone = 1; break;
                case 'ồ': baseChar = 'ô'; tone = 2; break;
                case 'ổ': baseChar = 'ô'; tone = 3; break;
                case 'ỗ': baseChar = 'ô'; tone = 4; break;
                case 'ộ': baseChar = 'ô'; tone = 5; break;

                case 'ớ': baseChar = 'ơ'; tone = 1; break;
                case 'ờ': baseChar = 'ơ'; tone = 2; break;
                case 'ở': baseChar = 'ơ'; tone = 3; break;
                case 'ỡ': baseChar = 'ơ'; tone = 4; break;
                case 'ợ': baseChar = 'ơ'; tone = 5; break;

                case 'ú': baseChar = 'u'; tone = 1; break;
                case 'ù': baseChar = 'u'; tone = 2; break;
                case 'ủ': baseChar = 'u'; tone = 3; break;
                case 'ũ': baseChar = 'u'; tone = 4; break;
                case 'ụ': baseChar = 'u'; tone = 5; break;

                case 'ứ': baseChar = 'ư'; tone = 1; break;
                case 'ừ': baseChar = 'ư'; tone = 2; break;
                case 'ử': baseChar = 'ư'; tone = 3; break;
                case 'ữ': baseChar = 'ư'; tone = 4; break;
                case 'ự': baseChar = 'ư'; tone = 5; break;

                case 'ý': baseChar = 'y'; tone = 1; break;
                case 'ỳ': baseChar = 'y'; tone = 2; break;
                case 'ỷ': baseChar = 'y'; tone = 3; break;
                case 'ỹ': baseChar = 'y'; tone = 4; break;
                case 'ỵ': baseChar = 'y'; tone = 5; break;
            }

            return isUpper ? char.ToUpper(baseChar) : baseChar;
        }

        public static char RemoveToneFromChar(char c)
        {
            return RemoveToneFromChar(c, out _);
        }

        public static List<char> SynchronizeBufferWithDisplay(string displayWord, InputMethod method, bool modernTone, List<CustomInputRule> customRules = null)
        {
            if (string.IsNullOrEmpty(displayWord)) return new List<char>();

            // 1. Tách dấu thanh từ displayWord
            int tone = 0;
            var baseChars = new List<char>();
            for (int i = 0; i < displayWord.Length; i++)
            {
                char norm = RemoveToneFromChar(displayWord[i], out int t);
                if (t > 0) tone = t;
                baseChars.Add(norm);
            }

            // 2. Chuyển đổi baseChars thành raw keystrokes theo kiểu gõ
            var keys = new List<char>();
            for (int i = 0; i < baseChars.Count; i++)
            {
                char c = baseChars[i];
                char lower = char.ToLower(c);
                bool isUpper = char.IsUpper(c);

                if (method == InputMethod.TuBinhTran)
                {
                    if (lower == 'đ')
                    {
                        keys.Add(isUpper ? 'D' : 'd');
                        keys.Add('d');
                    }
                    else if (lower == 'â')
                    {
                        keys.Add(isUpper ? '^' : '6');
                    }
                    else if (lower == 'ê')
                    {
                        keys.Add(isUpper ? '&' : '7');
                    }
                    else if (lower == 'ô')
                    {
                        keys.Add(isUpper ? '*' : '8');
                    }
                    else if (lower == 'ă')
                    {
                        keys.Add(isUpper ? '(' : '9');
                    }
                    else if (lower == 'ư')
                    {
                        keys.Add(isUpper ? '{' : '[');
                    }
                    else if (lower == 'ơ')
                    {
                        keys.Add(isUpper ? '}' : ']');
                    }
                    else
                    {
                        keys.Add(c);
                    }
                }
                else if (method == InputMethod.Telex || method == InputMethod.SimpleTelex)
                {
                    if (lower == 'đ') { keys.Add(isUpper ? 'D' : 'd'); keys.Add('d'); }
                    else if (lower == 'â') { keys.Add(isUpper ? 'A' : 'a'); keys.Add('a'); }
                    else if (lower == 'ê') { keys.Add(isUpper ? 'E' : 'e'); keys.Add('e'); }
                    else if (lower == 'ô') { keys.Add(isUpper ? 'O' : 'o'); keys.Add('o'); }
                    else if (lower == 'ă') { keys.Add(isUpper ? 'A' : 'a'); keys.Add('w'); }
                    else if (lower == 'ư') { keys.Add(isUpper ? 'U' : 'u'); keys.Add('w'); }
                    else if (lower == 'ơ') { keys.Add(isUpper ? 'O' : 'o'); keys.Add('w'); }
                    else { keys.Add(c); }
                }
                else if (method == InputMethod.Vni)
                {
                    if (lower == 'đ') { keys.Add(isUpper ? 'D' : 'd'); keys.Add('9'); }
                    else if (lower == 'â') { keys.Add(isUpper ? 'A' : 'a'); keys.Add('6'); }
                    else if (lower == 'ê') { keys.Add(isUpper ? 'E' : 'e'); keys.Add('6'); }
                    else if (lower == 'ô') { keys.Add(isUpper ? 'O' : 'o'); keys.Add('6'); }
                    else if (lower == 'ă') { keys.Add(isUpper ? 'A' : 'a'); keys.Add('8'); }
                    else if (lower == 'ư') { keys.Add(isUpper ? 'U' : 'u'); keys.Add('7'); }
                    else if (lower == 'ơ') { keys.Add(isUpper ? 'O' : 'o'); keys.Add('7'); }
                    else { keys.Add(c); }
                }
                else if (method == InputMethod.Custom)
                {
                    if (lower == 'đ') { keys.Add(isUpper ? 'D' : 'd'); keys.Add('d'); }
                    else if (lower == 'â') { keys.Add(isUpper ? 'A' : 'a'); keys.Add('a'); }
                    else if (lower == 'ê') { keys.Add(isUpper ? 'E' : 'e'); keys.Add('e'); }
                    else if (lower == 'ô') { keys.Add(isUpper ? 'O' : 'o'); keys.Add('o'); }
                    else if (lower == 'ă') { keys.Add(isUpper ? 'A' : 'a'); keys.Add('w'); }
                    else if (lower == 'ư') { keys.Add(isUpper ? 'U' : 'u'); keys.Add('w'); }
                    else if (lower == 'ơ') { keys.Add(isUpper ? 'O' : 'o'); keys.Add('w'); }
                    else { keys.Add(c); }
                }
                else
                {
                    keys.Add(c);
                }
            }

            // 3. Thêm dấu thanh vào cuối nếu có
            if (tone > 0)
            {
                if (method == InputMethod.TuBinhTran || method == InputMethod.Vni)
                {
                    keys.Add((char)('0' + tone));
                }
                else if (method == InputMethod.Telex || method == InputMethod.SimpleTelex)
                {
                    char[] telexTones = { '\0', 's', 'f', 'r', 'x', 'j' };
                    if (tone >= 1 && tone <= 5) keys.Add(telexTones[tone]);
                }
            }

            // 4. Tự kiểm tra tính nhất quán (Self-Verification)
            string testDisplay = TransformWord(keys, method, modernTone);
            if (string.Equals(testDisplay, displayWord, StringComparison.Ordinal))
            {
                return keys;
            }

            // Fallback an toàn: Trả về trực tiếp displayWord để độ dài buffer khớp 100% với màn hình
            return new List<char>(displayWord);
        }

        private static char AddToneToChar(char c, int tone)
        {
            char l = char.ToLower(c);
            bool isUpper = char.IsUpper(c);

            char res = c;
            switch (l)
            {
                case 'a':
                    res = tone == 1 ? 'á' : tone == 2 ? 'à' : tone == 3 ? 'ả' : tone == 4 ? 'ã' : 'ạ';
                    break;
                case 'ă':
                    res = tone == 1 ? 'ắ' : tone == 2 ? 'ằ' : tone == 3 ? 'ẳ' : tone == 4 ? 'ẵ' : 'ặ';
                    break;
                case 'â':
                    res = tone == 1 ? 'ấ' : tone == 2 ? 'ầ' : tone == 3 ? 'ẩ' : tone == 4 ? 'ẫ' : 'ậ';
                    break;
                case 'e':
                    res = tone == 1 ? 'é' : tone == 2 ? 'è' : tone == 3 ? 'ẻ' : tone == 4 ? 'ẽ' : 'ẹ';
                    break;
                case 'ê':
                    res = tone == 1 ? 'ế' : tone == 2 ? 'ề' : tone == 3 ? 'ể' : tone == 4 ? 'ễ' : 'ệ';
                    break;
                case 'i':
                    res = tone == 1 ? 'í' : tone == 2 ? 'ì' : tone == 3 ? 'ỉ' : tone == 4 ? 'ĩ' : 'ị';
                    break;
                case 'o':
                    res = tone == 1 ? 'ó' : tone == 2 ? 'ò' : tone == 3 ? 'ỏ' : tone == 4 ? 'õ' : 'ọ';
                    break;
                case 'ô':
                    res = tone == 1 ? 'ố' : tone == 2 ? 'ồ' : tone == 3 ? 'ổ' : tone == 4 ? 'ỗ' : 'ộ';
                    break;
                case 'ơ':
                    res = tone == 1 ? 'ớ' : tone == 2 ? 'ờ' : tone == 3 ? 'ở' : tone == 4 ? 'ỡ' : 'ợ';
                    break;
                case 'u':
                    res = tone == 1 ? 'ú' : tone == 2 ? 'ù' : tone == 3 ? 'ủ' : tone == 4 ? 'ũ' : 'ụ';
                    break;
                case 'ư':
                    res = tone == 1 ? 'ứ' : tone == 2 ? 'ừ' : tone == 3 ? 'ử' : tone == 4 ? 'ữ' : 'ự';
                    break;
                case 'y':
                    res = tone == 1 ? 'ý' : tone == 2 ? 'ỳ' : tone == 3 ? 'ỷ' : tone == 4 ? 'ỹ' : 'ỵ';
                    break;
            }

            return isUpper ? char.ToUpper(res) : res;
        }
    }
}
