using System.Collections.Generic;

namespace SsmsQuickTools.Features.AutoReplacement
{
    /// <summary>
    /// 通过从缓冲区开头扫描到光标处的文本，判断光标是否位于字符串、
    /// 方括号/引号内的标识符或 T-SQL 注释中。
    /// 纯逻辑：不依赖 SSMS 内部的分类器（未公开）。
    /// </summary>
    public static class SqlContextScanner
    {
        private enum State
        {
            Code,
            SingleQuoteString,
            BracketIdentifier,
            DoubleQuoteIdentifier,
            LineComment,
            BlockComment,
        }

        public static bool IsInsideLiteralOrComment(string textUpToCaret)
        {
            if (string.IsNullOrEmpty(textUpToCaret))
            {
                return false;
            }

            var state = State.Code;
            var blockCommentDepth = 0;
            var i = 0;
            var length = textUpToCaret.Length;

            while (i < length)
            {
                var c = textUpToCaret[i];

                switch (state)
                {
                    case State.Code:
                        if (c == '\'')
                        {
                            state = State.SingleQuoteString;
                            i++;
                        }
                        else if (c == '[')
                        {
                            state = State.BracketIdentifier;
                            i++;
                        }
                        else if (c == '"')
                        {
                            state = State.DoubleQuoteIdentifier;
                            i++;
                        }
                        else if (c == '-' && Peek(textUpToCaret, i + 1) == '-')
                        {
                            state = State.LineComment;
                            i += 2;
                        }
                        else if (c == '/' && Peek(textUpToCaret, i + 1) == '*')
                        {
                            state = State.BlockComment;
                            blockCommentDepth = 1;
                            i += 2;
                        }
                        else
                        {
                            i++;
                        }
                        break;

                    case State.SingleQuoteString:
                        if (c == '\'')
                        {
                            if (Peek(textUpToCaret, i + 1) == '\'')
                            {
                                i += 2; // '' 转义：仍在字符串内
                            }
                            else
                            {
                                state = State.Code;
                                i++;
                            }
                        }
                        else
                        {
                            i++;
                        }
                        break;

                    case State.BracketIdentifier:
                        if (c == ']')
                        {
                            state = State.Code;
                        }
                        i++;
                        break;

                    case State.DoubleQuoteIdentifier:
                        if (c == '"')
                        {
                            state = State.Code;
                        }
                        i++;
                        break;

                    case State.LineComment:
                        if (c == '\n')
                        {
                            state = State.Code;
                        }
                        i++;
                        break;

                    case State.BlockComment:
                        if (c == '/' && Peek(textUpToCaret, i + 1) == '*')
                        {
                            blockCommentDepth++;
                            i += 2;
                        }
                        else if (c == '*' && Peek(textUpToCaret, i + 1) == '/')
                        {
                            blockCommentDepth--;
                            i += 2;
                            if (blockCommentDepth == 0)
                            {
                                state = State.Code;
                            }
                        }
                        else
                        {
                            i++;
                        }
                        break;
                }
            }

            return state != State.Code;
        }

        private static char Peek(string text, int index) => index < text.Length ? text[index] : '\0';
    }
}
