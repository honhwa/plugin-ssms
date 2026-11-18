using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using Microsoft.Data.SqlClient;
using Microsoft.SqlServer.Management.Smo.RegSvrEnum;
using Microsoft.SqlServer.Management.UI.VSIntegration.Editors;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.TextManager.Interop;

namespace SsmsQuickTools.Ssms
{
    /// <summary>
    /// <see cref="SsmsHost.TryReconnectActiveWindow"/> 的结果。
    /// </summary>
    public enum ReconnectOutcome
    {
        /// <summary>同一服务器：仅切换了活动窗口的数据库。</summary>
        DatabaseChanged,

        /// <summary>不同服务器（或未连接的窗口）：活动窗口已重新连接。</summary>
        Reconnected,

        /// <summary>没有活动的查询窗口；调用方应打开一个新窗口。</summary>
        NoQueryWindow,

        /// <summary>有查询正在执行或存在打开的事务；未改动连接。</summary>
        Blocked,

        /// <summary>重新连接失败（原因见输出参数）。</summary>
        Failed,
    }

    /// <summary>
    /// 访问 SSMS 内部 API（SQLEditors.dll / SqlWorkbench.Interfaces.dll）的统一入口。
    /// 此处所有调用使用的类型都已针对 SSMS 22.6.11806.211 验证；SSMS 官方不支持这一接口层，
    /// 且它在不同版本间可能发生变化（见 docs/PLAN.md）。
    /// </summary>
    public static class SsmsHost
    {
        private const BindingFlags InstanceAny = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;


        /// <summary>
        /// 活动查询窗口的连接信息；若没有活动窗口或其未连接则返回 null。
        /// </summary>
        public static UIConnectionInfo GetActiveConnectionInfo()
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            var current = ScriptFactory.Instance?.CurrentlyActiveWndConnectionInfo;
            if (current == null || !current.Live)
            {
                return null;
            }

            return current.UIConnectionInfo;
        }

        /// <summary>
        /// 就地将活动查询窗口重新连接到 <paramref name="target"/>/<paramref name="database"/>
        /// （快速连接，里程碑 1）。若活动窗口已连接到同一服务器，则仅切换数据库
        /// （使用 <c>SqlScriptEditorControl</c> 的公共属性 <c>CurrentDB</c>，与 SSMS 原生数据库下拉框
        /// 使用相同的途径）。若是不同服务器，则断开并重新连接窗口
        /// （<c>Disconnect()</c> + <c>ISqlScriptWindowWithConnection.SetConnection</c>）。
        /// 不会用新窗口替换任何现有窗口：当结果为 <see cref="ReconnectOutcome.NoQueryWindow"/> 时，
        /// 由调用方负责打开新窗口。
        /// </summary>
        /// <param name="target">目标连接（服务器 + 身份验证）。</param>
        /// <param name="database">目标数据库。</param>
        /// <param name="openConnection">
        /// 打开一条已连接到 <paramref name="database"/> 的新 ADO.NET 连接。仅在需要完全重连时调用
        /// （不同服务器或未连接的窗口）；"同一数据库、同一服务器"的情形不会打开任何连接。
        /// 返回的连接由本方法接管：重连成功则由 SSMS 窗口采纳，失败则在返回前被释放 (Dispose)。
        /// </param>
        public static ReconnectOutcome TryReconnectActiveWindow(UIConnectionInfo target, string database, Func<IDbConnection> openConnection, out string reason)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            reason = null;

            var docView = GetActiveDocView();
            if (!(docView is ISqlScriptWindowWithConnection scriptWindow))
            {
                return ReconnectOutcome.NoQueryWindow;
            }

            var windowType = docView.GetType();

            // 保护检查：查询正在执行。IsExecuting 在基类 ScriptAndResultsEditorControl 中是
            // "family"（protected）成员；SqlScriptEditorControl 未重写它。
            if (TryGetInheritedPropertyValue(docView, windowType, "IsExecuting", out bool isExecuting) && isExecuting)
            {
                reason = "活动窗口中正在执行查询。";
                return ReconnectOutcome.Blocked;
            }

            var connectionState = docView as Microsoft.SqlServer.Management.UI.VSIntegration.ISqlToolsWindowWithConnectionState;
            var isConnected = connectionState?.IsConnected ?? false;
            var activeInfo = connectionState?.Connection;

            // 保护检查：存在打开的事务。直接在活动连接上查询 @@TRANCOUNT
            // （字段 "m_connection"，声明于 ScriptAndResultsEditorControl），
            // 而不使用 SSMS 的事务方法，因为那些方法会弹出提交/回滚对话框。
            if (isConnected && TryGetInheritedFieldValue(docView, windowType, "m_connection", out IDbConnection activeConnection)
                && activeConnection != null && activeConnection.State == ConnectionState.Open
                && HasOpenTransaction(activeConnection))
            {
                reason = "活动窗口中存在未提交的事务。";
                return ReconnectOutcome.Blocked;
            }

            var sameServer = isConnected && activeInfo != null
                && string.Equals(activeInfo.ServerName, target.ServerName, StringComparison.OrdinalIgnoreCase)
                && activeInfo.AuthenticationType == target.AuthenticationType
                // 同一服务器但使用其他 SQL 用户不算"同一连接"：仅切换 CurrentDB 会让窗口
                // 保留旧的凭据，因此按不同服务器处理并重新连接（AuthenticationType 1 = SQL Server）。
                && (target.AuthenticationType != 1
                    || string.Equals(activeInfo.UserName ?? string.Empty, target.UserName ?? string.Empty, StringComparison.OrdinalIgnoreCase));

            if (sameServer)
            {
                if (TrySetInheritedPropertyValue(docView, windowType, "CurrentDB", database, out var setError))
                {
                    return ReconnectOutcome.DatabaseChanged;
                }

                reason = "无法更改数据库: " + setError;
                return ReconnectOutcome.Failed;
            }

            IDbConnection dbConnection;
            try
            {
                dbConnection = openConnection();
            }
            catch (Exception ex)
            {
                reason = "无法打开连接: " + ex.Message;
                return ReconnectOutcome.Failed;
            }

            try
            {
                if (isConnected && !TryInvokeInheritedMethod(docView, windowType, "Disconnect", Array.Empty<object>(), out var disconnectError))
                {
                    reason = "无法断开活动窗口的连接: " + disconnectError;
                    dbConnection.Dispose();
                    return ReconnectOutcome.Failed;
                }

                // 从此处开始，dbConnection 的所有权归 SetConnection（与被本方法替换的代码一致）；
                // 若调用失败，该连接尚未被其他对象采纳。
                scriptWindow.SetConnection(target, dbConnection);
            }
            catch (Exception ex)
            {
                reason = "无法重新连接活动窗口: " + ex.Message;
                dbConnection.Dispose();
                return ReconnectOutcome.Failed;
            }

            // 尽力而为：刷新状态栏、数据库下拉框和执行选项，与 SSMS 通过自身对话框连接后
            // 所做的一致。若该成员不存在或调用失败，连接已经建立，不会回滚任何内容。
            if (TryGetInheritedFieldValue(docView, windowType, "m_connectionInfoList", out object groupInfo)
                && TryGetInheritedFieldValue(docView, windowType, "m_connection", out object adoptedConnection))
            {
                TryInvokeInheritedMethod(docView, windowType, "OnScriptGotNewConnection", new[] { groupInfo, adoptedConnection }, out _);
            }

            return ReconnectOutcome.Reconnected;
        }

        private static bool HasOpenTransaction(IDbConnection connection)
        {
            try
            {
                using (var command = connection.CreateCommand())
                {
                    command.CommandText = "SELECT @@TRANCOUNT";
                    var result = command.ExecuteScalar();
                    return result != null && Convert.ToInt32(result) > 0;
                }
            }
            catch
            {
                // 若无法查询（连接不稳定等），不会因此阻止重连；
                // 其他保护措施/重连尝试本身会发现问题。
                return false;
            }
        }

        /// <summary>
        /// 查找某个类型（或其基类链），直到找到声明了目标成员的类型。
        /// 对非公开成员的反射只有向声明该成员的类型查询时才能找到，向派生类型查询则不行。
        /// </summary>
        private static Type FindDeclaringType(Type type, Func<Type, bool> declaresMember)
        {
            for (var t = type; t != null; t = t.BaseType)
            {
                if (declaresMember(t))
                {
                    return t;
                }
            }

            return null;
        }

        private static bool TryGetInheritedFieldValue<T>(object instance, Type type, string fieldName, out T value)
        {
            try
            {
                var declaringType = FindDeclaringType(type, t => t.GetField(fieldName, InstanceAny | BindingFlags.DeclaredOnly) != null);
                var field = declaringType?.GetField(fieldName, InstanceAny | BindingFlags.DeclaredOnly);
                if (field != null && field.GetValue(instance) is T typed)
                {
                    value = typed;
                    return true;
                }
            }
            catch
            {
                // 在此 SSMS 版本中成员缺失或形式发生变化：按"不可用"处理，而不传播异常。
            }

            value = default;
            return false;
        }

        private static bool TryGetInheritedPropertyValue<T>(object instance, Type type, string propertyName, out T value)
        {
            try
            {
                var declaringType = FindDeclaringType(type, t => t.GetProperty(propertyName, InstanceAny | BindingFlags.DeclaredOnly) != null);
                var property = declaringType?.GetProperty(propertyName, InstanceAny | BindingFlags.DeclaredOnly);
                if (property != null && property.GetValue(instance) is T typed)
                {
                    value = typed;
                    return true;
                }
            }
            catch
            {
            }

            value = default;
            return false;
        }

        private static bool TrySetInheritedPropertyValue(object instance, Type type, string propertyName, object value, out string error)
        {
            try
            {
                var declaringType = FindDeclaringType(type, t => t.GetProperty(propertyName, InstanceAny | BindingFlags.DeclaredOnly) != null);
                var property = declaringType?.GetProperty(propertyName, InstanceAny | BindingFlags.DeclaredOnly);
                if (property == null)
                {
                    error = "属性 '" + propertyName + "' 未找到。";
                    return false;
                }

                property.SetValue(instance, value);
                error = null;
                return true;
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                error = ex.InnerException.Message;
                return false;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        private static bool TryInvokeInheritedMethod(object instance, Type type, string methodName, object[] args, out string error)
        {
            try
            {
                var declaringType = FindDeclaringType(type, t => t.GetMethod(methodName, InstanceAny | BindingFlags.DeclaredOnly) != null);
                var method = declaringType?.GetMethod(methodName, InstanceAny | BindingFlags.DeclaredOnly);
                if (method == null)
                {
                    error = "方法 '" + methodName + "' 未找到。";
                    return false;
                }

                method.Invoke(instance, args);
                error = null;
                return true;
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                error = ex.InnerException.Message;
                return false;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        /// <summary>
        /// 当某类型声明了多个同名重载时，调用其中无参数的那个继承方法
        /// （此时 <c>GetMethod(string, BindingFlags)</c> 会抛出 <see cref="AmbiguousMatchException"/>，
        /// 与 <see cref="TryInvokeInheritedMethod"/> 不同）。尽力而为：失败则不做任何操作。
        /// </summary>
        private static void InvokeParameterlessInheritedMethod(object instance, Type type, string methodName)
        {
            try
            {
                var declaringType = FindDeclaringType(type, t => Array.Exists(
                    t.GetMethods(InstanceAny | BindingFlags.DeclaredOnly),
                    m => m.Name == methodName && m.GetParameters().Length == 0));
                var method = declaringType?.GetMethods(InstanceAny | BindingFlags.DeclaredOnly)
                    .FirstOrDefault(m => m.Name == methodName && m.GetParameters().Length == 0);
                method?.Invoke(instance, Array.Empty<object>());
            }
            catch
            {
                // 尽力而为：若无法强制展开，EnsureChildrenLoaded 会按"未及时加载"处理
                // （上面的搜索只是找不到对象，从而进入"未找到"流程）。
            }
        }

        /// <summary>
        /// 打开一个新的空白查询窗口，使用与当前相同的活动连接
        /// （若没有活动连接则不连接），并插入给定的文本。
        /// </summary>
        public static void OpenNewScriptWindow(string text, UIConnectionInfo connectionInfo, System.Data.IDbConnection dbConnection)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            if (connectionInfo != null)
            {
                ScriptFactory.Instance.CreateNewBlankScript(ScriptType.Sql, connectionInfo, dbConnection);
            }
            else
            {
                ScriptFactory.Instance.CreateNewBlankScript(ScriptType.Sql);
            }

            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            // 新建的窗口会成为活动窗口；将文本插入其中。
            InsertTextIntoActiveView(text);
        }

        /// <summary>
        /// 向活动文本视图插入文本（替换当前选中内容；若无选中内容则在光标位置插入）。
        /// </summary>
        public static void InsertTextIntoActiveView(string text)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            var textManager = ServiceProvider.GlobalProvider.GetService(typeof(SVsTextManager)) as IVsTextManager;
            if (textManager == null)
            {
                return;
            }

            if (ErrorHandler.Failed(textManager.GetActiveView(1, null, out var view)) || view == null)
            {
                return;
            }

            if (ErrorHandler.Failed(view.GetBuffer(out var buffer)) || buffer == null)
            {
                return;
            }

            view.GetSelection(out var startLine, out var startCol, out var endLine, out var endCol);

            var textPtr = System.Runtime.InteropServices.Marshal.StringToCoTaskMemUni(text);
            try
            {
                buffer.ReplaceLines(startLine, startCol, endLine, endCol, textPtr, text.Length, new TextSpan[1]);
            }
            finally
            {
                System.Runtime.InteropServices.Marshal.FreeCoTaskMem(textPtr);
            }
        }

        /// <summary>
        /// 活动编辑器中选中的文本；若没有活动编辑器则返回 null。
        /// </summary>
        public static string GetActiveSelectedText()
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            var view = GetActiveTextView();
            if (view == null)
            {
                return null;
            }

            if (ErrorHandler.Failed(view.GetSelectedText(out var text)))
            {
                return null;
            }

            return text;
        }

        /// <summary>
        /// 活动编辑器中光标下的单词（候选对象名称）；若没有活动编辑器或光标不在有效文本上，
        /// 则返回 null。在没有显式选中内容时作为回退使用（里程碑 3）。
        /// </summary>
        public static string GetWordUnderCursor()
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            var view = GetActiveTextView();
            if (view == null)
            {
                return null;
            }

            if (ErrorHandler.Failed(view.GetCaretPos(out var line, out var column)))
            {
                return null;
            }

            if (ErrorHandler.Failed(view.GetBuffer(out var buffer)) || buffer == null)
            {
                return null;
            }

            if (ErrorHandler.Failed(buffer.GetLengthOfLine(line, out var lineLength)))
            {
                return null;
            }

            if (ErrorHandler.Failed(buffer.GetLineText(line, 0, line, lineLength, out var lineText)) || string.IsNullOrEmpty(lineText))
            {
                return null;
            }

            return ExtractNameTokenAt(lineText, column);
        }

        /// <summary>
        /// 提取包含指定位置的"SQL 对象名称"类 token（字母、数字、'_'、'@'、'#'、'.'、'['、']'），
        /// 向左右两侧扩展。纯逻辑。
        /// </summary>
        private static string ExtractNameTokenAt(string lineText, int column)
        {
            bool IsNameChar(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '@' || c == '#' || c == '.' || c == '[' || c == ']';

            if (column < 0 || column > lineText.Length)
            {
                return null;
            }

            var start = column;
            var end = column;

            // 若光标恰好位于 token 之后（例如行尾）或两个 token 之间，
            // 优先使用左侧字符来判断光标下是否有内容。
            if (start == lineText.Length || !IsNameChar(lineText[start]))
            {
                if (start > 0 && IsNameChar(lineText[start - 1]))
                {
                    start--;
                    end = start + 1;
                }
                else
                {
                    return null;
                }
            }

            while (start > 0 && IsNameChar(lineText[start - 1]))
            {
                start--;
            }

            while (end < lineText.Length && IsNameChar(lineText[end]))
            {
                end++;
            }

            var token = lineText.Substring(start, end - start).Trim('.');
            return string.IsNullOrEmpty(token) ? null : token;
        }

        /// <summary>
        /// 活动的文本视图 (IVsTextView)；若没有则返回 null。公开此接口是为了让
        /// AutoReplacementService 能在其上挂载命令过滤器。
        /// </summary>
        public static IVsTextView GetActiveTextView()
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            var textManager = ServiceProvider.GlobalProvider.GetService(typeof(SVsTextManager)) as IVsTextManager;
            if (textManager == null)
            {
                return null;
            }

            return ErrorHandler.Failed(textManager.GetActiveView(1, null, out var view)) ? null : view;
        }

        private static object GetActiveDocView()
        {
            var monitorSelection = ServiceProvider.GlobalProvider.GetService(typeof(SVsShellMonitorSelection)) as IVsMonitorSelection;
            if (monitorSelection == null)
            {
                return null;
            }

            monitorSelection.GetCurrentElementValue((uint)VSConstants.VSSELELEMID.SEID_WindowFrame, out var frameObj);
            if (!(frameObj is IVsWindowFrame frame))
            {
                return null;
            }

            return ErrorHandler.Succeeded(frame.GetProperty((int)__VSFPROPID.VSFPROPID_DocView, out var docView))
                ? docView
                : null;
        }

        // 为找到 "Databases" 文件夹和目标数据库，以及数据库中的对象，
        // 而遍历的 Object Explorer 树层数。
        // 中间文件夹的名称未知（它们是本地化的，且没有对应的公共常量），因此搜索不按文件夹文本过滤：
        // 展开并遍历到此深度为止所遇到的所有内容，仅将每个节点的名称与目标比较。
        // 见 docs/PLAN.md 和 specs/01（风险：Object Explorer 的 API 未文档化）。
        private const int LocateDatabaseMaxDepth = 2;
        private const int LocateObjectMaxDepth = 4;

        // 首次展开一个用户尚未触碰过的服务器节点时，在填充 "Databases" 之前可能会从头建立连接
        // （握手 + 身份验证）；手动测试发现 10 秒在这种情况下不够（重试时树已经"热"了才行）。
        // 30 秒留有裕量，同时当连接确实中断时也不会无限期卡住 UI
        // （EnsureChildrenLoaded 在等待期间仍会驱动消息循环）。
        private const int EnsureChildrenLoadedTimeoutMs = 30000;

        /// <summary>
        /// 在 Object Explorer 树中定位并选中对象 <paramref name="schema"/>.<paramref name="objectName"/>
        /// （若未按架构限定，则仅用 <paramref name="objectName"/>——触发器即属此情形，
        /// 它们在树中挂在其父表/视图下，没有架构前缀），
        /// 该对象位于 <paramref name="connectionInfo"/> 所指服务器的 <paramref name="database"/> 数据库中。
        /// 会强制展开用户尚未展开的文件夹。若 Object Explorer 中没有该服务器/数据库的节点，
        /// 或对象在已展开的树中未出现，则调用 <paramref name="onNotFound"/>
        /// （附带具体原因以便诊断），且不修改任何内容。不会连接或搜索其他服务器或连接
        /// （里程碑/spec 01）。
        /// </summary>
        public static void LocateObjectInObjectExplorer(UIConnectionInfo connectionInfo, string database, string schema, string objectName, Action<string> onNotFound)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            var control = FindObjectExplorerControl(out var controlDiagnostic);
            if (control == null)
            {
                onNotFound("未找到 Object Explorer 面板（是否已打开？）。已遍历窗口: " + controlDiagnostic);
                return;
            }

            var serverNode = FindImmediateChildByName(control.Nodes, connectionInfo.ServerName);
            if (serverNode == null)
            {
                onNotFound("在 Object Explorer 中未找到服务器 \"" + connectionInfo.ServerName + "\" 的节点。");
                return;
            }

            var databaseNode = FindNodeByName(serverNode, new[] { database }, LocateDatabaseMaxDepth);
            if (databaseNode == null)
            {
                onNotFound("在 Object Explorer 中该服务器下未找到数据库 \"" + database + "\"。");
                return;
            }

            var candidateNames = new[] { schema + "." + objectName, objectName };
            var objectNode = FindNodeByName(databaseNode, candidateNames, LocateObjectMaxDepth);
            if (objectNode == null)
            {
                onNotFound("在该数据库的树中未找到对象（已探索的最大深度: " + LocateObjectMaxDepth + " 层）。");
                return;
            }

            // 搜索会展开路径上经过的所有文件夹（不仅仅是最终通向对象的那个），
            // 因此若不做这一步，树中会留下多余展开的分支（例如"安全性"、"视图"、"可编程性"）。
            // 折叠除所找到对象的祖先链以外的所有节点，与 SSMS 原生的 "Locate" 行为一致。
            CollapseExceptAncestorsOf(control.Nodes, objectNode);

            control.SelectedNode = objectNode;
            objectNode.EnsureVisible();
            control.Focus();
        }

        private static void CollapseExceptAncestorsOf(TreeNodeCollection roots, TreeNode target)
        {
            var ancestors = new HashSet<TreeNode>();
            for (var node = target.Parent; node != null; node = node.Parent)
            {
                ancestors.Add(node);
            }

            foreach (TreeNode root in roots)
            {
                CollapseExceptAncestorsRecursive(root, ancestors);
            }
        }

        private static void CollapseExceptAncestorsRecursive(TreeNode node, HashSet<TreeNode> ancestors)
        {
            foreach (TreeNode child in node.Nodes)
            {
                CollapseExceptAncestorsRecursive(child, ancestors);
            }

            if (ancestors.Contains(node))
            {
                node.Expand();
            }
            else
            {
                node.Collapse();
            }
        }

        // Microsoft.SqlServer.Management.SqlStudio.Explorer.ObjectExplorerToolWindow 的完整名称，
        // 即在 SSMS 22 中承载 ObjectExplorerControl 的 ToolWindowPane
        // （已针对 SSMS 22.6.11806.211 手动测试确认：Object Explorer 工具窗口的 DocView
        // 并不是该控件本身）。通过类型名称识别它，并用反射读取其公共属性 "Control"——
        // 而非直接引用该 DLL——因为它依赖 Microsoft.VisualStudio.Shell.15.0 v18.0
        // （SSMS 22 的 VS2022 shell），比本项目的 Microsoft.VisualStudio.SDK 17.11 更新
        // （直接引用会导致编译中断，CS1705）。见 lib/ssms22.6/README.md。
        private const string ObjectExplorerToolWindowTypeName = "Microsoft.SqlServer.Management.SqlStudio.Explorer.ObjectExplorerToolWindow";

        /// <summary>
        /// Object Explorer 树的活动实例（作为公共 <see cref="TreeView"/>；实际类
        /// <c>ObjectExplorerControl</c> 是 ObjectExplorer.dll 的内部类），在所有已注册的工具窗口中
        /// 查找——SSMS 的 Object Explorer 窗口的公共 GUID 未知。
        /// </summary>
        private static TreeView FindObjectExplorerControl() => FindObjectExplorerControl(out _);

        /// <summary>
        /// 与 <see cref="FindObjectExplorerControl()"/> 相同，但当找不到面板时，
        /// 还会在 <paramref name="diagnostic"/> 中返回所遍历的每个工具窗口的标题，
        /// 以便诊断（例如面板已关闭或尚未注册）。
        /// </summary>
        private static TreeView FindObjectExplorerControl(out string diagnostic)
        {
            var seen = new System.Text.StringBuilder();

            var uiShell = ServiceProvider.GlobalProvider.GetService(typeof(SVsUIShell)) as IVsUIShell;
            if (uiShell == null)
            {
                diagnostic = "无法获取 SVsUIShell。";
                return null;
            }

            if (ErrorHandler.Failed(uiShell.GetToolWindowEnum(out var frames)) || frames == null)
            {
                diagnostic = "GetToolWindowEnum 失败或返回 null。";
                return null;
            }

            var fetched = new IVsWindowFrame[1];
            while (frames.Next(1, fetched, out var count) == VSConstants.S_OK && count == 1)
            {
                var frame = fetched[0];
                var caption = ErrorHandler.Succeeded(frame.GetProperty((int)__VSFPROPID.VSFPROPID_Caption, out var captionObj))
                    ? captionObj as string
                    : null;
                seen.Append("[").Append(caption).Append("] ");

                if (ErrorHandler.Failed(frame.GetProperty((int)__VSFPROPID.VSFPROPID_DocView, out var docView)))
                {
                    continue;
                }

                if (docView != null && docView.GetType().FullName == ObjectExplorerToolWindowTypeName
                    && TryGetInheritedPropertyValue(docView, docView.GetType(), "Control", out TreeView control))
                {
                    diagnostic = null;
                    return control;
                }
            }

            diagnostic = seen.ToString();
            return null;
        }

        private static TreeNode FindImmediateChildByName(TreeNodeCollection nodes, string name)
        {
            foreach (TreeNode node in nodes)
            {
                if (string.Equals(NodeName(node), name, StringComparison.OrdinalIgnoreCase))
                {
                    return node;
                }
            }

            return null;
        }

        /// <summary>
        /// 在 <paramref name="root"/> 之下（不含其自身）进行广度优先搜索，最多
        /// <paramref name="maxDepth"/> 层，并展开每个尚未加载的惰性文件夹
        /// （<see cref="EnsureChildrenLoaded"/>）。返回名称与 <paramref name="candidateNames"/>
        /// 中任一项匹配（不区分大小写）的第一个节点。
        /// </summary>
        private static TreeNode FindNodeByName(TreeNode root, string[] candidateNames, int maxDepth)
        {
            var frontier = new Queue<KeyValuePair<TreeNode, int>>();
            frontier.Enqueue(new KeyValuePair<TreeNode, int>(root, 0));

            while (frontier.Count > 0)
            {
                var current = frontier.Dequeue();
                var node = current.Key;
                var depth = current.Value;

                if (depth > 0)
                {
                    var name = NodeName(node);
                    foreach (var candidate in candidateNames)
                    {
                        if (string.Equals(name, candidate, StringComparison.OrdinalIgnoreCase))
                        {
                            return node;
                        }
                    }
                }

                if (depth >= maxDepth)
                {
                    continue;
                }

                EnsureChildrenLoaded(node);
                foreach (TreeNode child in node.Nodes)
                {
                    frontier.Enqueue(new KeyValuePair<TreeNode, int>(child, depth + 1));
                }
            }

            return null;
        }

        // "NodeName" 是 ExplorerHierarchyNode（内部类）的公共属性，包含对象的"原始"名称
        // （不含 DisplayName 可能携带的图标/状态）；TreeNode 未声明该属性，因此通过反射读取，
        // 若节点不是该类型或该属性不存在，则回退到 Text（它始终可用，是 TreeNode 的公共属性）。
        private static string NodeName(TreeNode node) =>
            TryGetInheritedPropertyValue(node, node.GetType(), "NodeName", out string name) ? name : node.Text;

        /// <summary>
        /// 强制加载一个用户尚未展开的节点的子节点
        /// （ExplorerHierarchyNode（内部类）的公共方法 <c>EnumerateChildren()</c>），
        /// 并等待其完成——由于加载在另一个线程运行并回调 UI 线程通知完成，等待期间会驱动消息循环——
        /// 同时设置时间上限，以免在某处等待一个已中断的连接时卡住 UI。
        /// </summary>
        private static void EnsureChildrenLoaded(TreeNode node)
        {
            if (!TryGetInheritedPropertyValue(node, node.GetType(), "ChildrenEnumerated", out bool alreadyLoaded) || alreadyLoaded)
            {
                return;
            }

            InvokeParameterlessInheritedMethod(node, node.GetType(), "EnumerateChildren");

            var deadline = Environment.TickCount + EnsureChildrenLoadedTimeoutMs;
            while (TryGetInheritedPropertyValue(node, node.GetType(), "ChildrenEnumerated", out bool loaded) && !loaded && Environment.TickCount < deadline)
            {
                Application.DoEvents();
                System.Threading.Thread.Sleep(15);
            }
        }

        /// <summary>
        /// 为一次性查询（里程碑 3：OBJECT_DEFINITION / SMO）构建独立的 ADO.NET 连接字符串。
        /// 仅涵盖 Windows 和 SQL 身份验证；对于 Microsoft Entra ID，用户需要复制脚本，
        /// 并在一个已连接的窗口中自行执行。
        /// </summary>
        public static string BuildConnectionString(UIConnectionInfo info, string database)
        {
            if (info == null)
            {
                throw new ArgumentNullException(nameof(info));
            }

            var builder = new SqlConnectionStringBuilder
            {
                DataSource = info.ServerName,
                ApplicationName = "SsmsQuickTools",
                ConnectTimeout = 15,
                // Microsoft.Data.SqlClient 默认要求 Encrypt=true；本地/开发实例若没有有效证书，
                // 在未显式信任服务器证书时会因"证书链不受信任"而失败。
                TrustServerCertificate = true,
            };

            if (!string.IsNullOrEmpty(database))
            {
                builder.InitialCatalog = database;
            }

            // AuthenticationType：0 = Windows，1 = SQL Server。此处不支持其他值
            // （Entra ID 的各种变体）；作为尽力而为回退到 Windows。
            if (info.AuthenticationType == 1 && !string.IsNullOrEmpty(info.UserName))
            {
                builder.UserID = info.UserName;
                builder.Password = info.Password ?? string.Empty;
            }
            else
            {
                builder.IntegratedSecurity = true;
            }

            return builder.ConnectionString;
        }
    }
}
