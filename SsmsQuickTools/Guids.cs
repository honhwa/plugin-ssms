using System;

namespace SsmsQuickTools
{
    /// <summary>
    /// 包和命令集的 GUID，在托管代码与 .vsct 文件之间共享。
    /// 必须与其中定义的常量完全一致。
    /// </summary>
    internal static class PackageGuids
    {
        public const string PackageString = "016d6f06-3db3-4bd2-a0b7-c19e4d1a3232";
        public static readonly Guid Package = new Guid(PackageString);

        // 通用命令（Tools 菜单、Quick Connect 工具栏）
        public const string QuickToolsCmdSetString = "2e7f3eab-6748-4aa6-bdcf-9c69e43a48fd";
        public static readonly Guid QuickToolsCmdSet = new Guid(QuickToolsCmdSetString);

        // 文本编辑器的上下文菜单（生成 CREATE / 生成 ALTER）
        public const string EditorContextCmdSetString = "d71b3e2f-929e-4f15-9652-e299c6a4b288";
        public static readonly Guid EditorContextCmdSet = new Guid(EditorContextCmdSetString);
    }

    internal static class PkgCmdId
    {
        // Quick Connect 工具栏
        public const uint QuickConnectToolbar = 0x1000;
        public const uint QuickConnectToolbarGroup = 0x1001;

        // 主菜单栏中的顶级菜单 "Quick Tools"：命令的标准归属位置。
        public const uint QuickToolsMenu = 0x1100;
        public const uint QuickToolsMenuGroup = 0x1101;
        public const uint AboutMenuGroup = 0x1102;
        public const uint ConnectionsMenuGroup = 0x1103;

        public const uint ConnectionCombo = 0x0100;
        public const uint ConnectionComboGetList = 0x0101;

        // "网格数据脚本"命令（Quick Tools 菜单）
        public const uint ScriptDataCommand = 0x0200;

        // "将所选内容复制为 XML Spreadsheet"命令（Quick Tools 菜单）
        public const uint CopyXmlSpreadsheetCommand = 0x0201;

        // "生成 CREATE" / "生成 ALTER"命令（Quick Tools 菜单）
        public const uint GenerateCreateCommand = 0x0300;
        public const uint GenerateAlterCommand = 0x0301;

        // "展开 token"命令（Quick Tools 菜单）——Auto Replacement 的计划 C
        public const uint ExpandTokenCommand = 0x0202;

        // "About"命令（Quick Tools 菜单）
        public const uint AboutCommand = 0x0203;
        // "在对象资源管理器中定位"命令（Quick Tools > Query 菜单）
        public const uint LocateObjectCommand = 0x0204;
        // "将所选内容复制为逗号分隔列表"命令（Quick Tools > Results Grid 菜单）
        public const uint CopyCommaListCommand = 0x0205;

        // "管理快速连接..."命令（Quick Tools 菜单）：连接管理器。
        public const uint ManageConnectionsCommand = 0x0206;
    }
}
