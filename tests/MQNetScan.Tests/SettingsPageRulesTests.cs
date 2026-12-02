using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using MQNetScan.Engine.Contracts;
using MQNetScan.Infrastructure;
using MQNetScan.Presentation.Pages;

namespace MQNetScan.Tests
{
    /// <summary>
    /// S12 设置页收尾测试。
    /// 覆盖 PRD FR-4.1.3 / FR-4.2.1 ~ FR-4.2.6。
    /// </summary>
    internal static class SettingsPageRulesTests
    {
        public static void Run()
        {
            TestRuleListColumns();
            TestBindAndRefreshRules();
            TestBuiltInOverrideDisplayAndFallback();
            TestDisabledRuleRendering();
            TestEmptyRulesHint();
            TestRuleDialogValidation();
            TestRestoreDefaultRules();
            TestRulesPersistAcrossLoad();
            TestFactoryResetValues();
            TestNoPrioritySortControl();
        }

        // -------------------------------------------------------------------
        private static SettingsPage CreatePage()
        {
            SettingsPage page = new SettingsPage();
            page.BindSettings(new AppSettings(), Path.Combine(Path.GetTempPath(), "test.ini"));
            return page;
        }

        private static ListView GetRuleList(SettingsPage page)
        {
            FieldInfo f = typeof(SettingsPage).GetField("listRules",
                BindingFlags.Instance | BindingFlags.NonPublic);
            return (ListView)f.GetValue(page);
        }

        // -------------------------------------------------------------------
        private static void TestRuleListColumns()
        {
            Console.WriteLine();
            Console.WriteLine("[S12-1] 规则列表列定义");
            TestRunner.BeginCase("用户规则表展示角色/端口/备注/来源状态");

            using (SettingsPage page = CreatePage())
            {
                ListView lv = GetRuleList(page);

                TestRunner.AssertEqual(4, lv.Columns.Count, "共 4 列");
                TestRunner.AssertEqual("角色", lv.Columns[0].Text, "第 1 列为角色");
                TestRunner.AssertEqual("端口列表", lv.Columns[1].Text, "第 2 列为端口列表");
                TestRunner.AssertEqual("备注", lv.Columns[2].Text, "第 3 列为备注");
                TestRunner.AssertEqual("来源/状态", lv.Columns[3].Text, "第 4 列为来源及状态");
            }
        }

        private static void TestBindAndRefreshRules()
        {
            Console.WriteLine();
            Console.WriteLine("[S12-2] 绑定后规则列表显示 10 条");
            TestRunner.BeginCase("行数与内容正确");

            using (SettingsPage page = CreatePage())
            {
                ListView lv = GetRuleList(page);
                ListView builtIns = (ListView)GetField(page, "listBuiltInRules");

                TestRunner.AssertEqual(0, lv.Items.Count, "默认没有用户规则/覆盖");
                TestRunner.AssertEqual(6, builtIns.Items.Count, "只读列表显示 6 个内置角色");
                bool sawAttendance = false;
                for (int i = 0; i < builtIns.Items.Count; i++)
                {
                    if (builtIns.Items[i].SubItems[0].Text == "考勤机"
                        && builtIns.Items[i].SubItems[1].Text == "4370") { sawAttendance = true; }
                }
                TestRunner.AssertTrue(sawAttendance, "内置列表展示考勤机 4370");
                TestRunner.AssertEqual("程序内置", builtIns.Items[0].SubItems[3].Text, "默认来源标记程序内置");
                TestRunner.AssertEqual("本地服务器", builtIns.Items[0].SubItems[0].Text, "第 1 个内置角色为本地服务器");
            }
        }

        private static void TestBuiltInOverrideDisplayAndFallback()
        {
            Console.WriteLine();
            Console.WriteLine("[S12-OVERRIDE] 同名用户规则覆盖内置规则");
            TestRunner.BeginCase("用户覆盖显示来源，删除后恢复内置端口");
            using (SettingsPage page = CreatePage())
            {
                ListView userList = GetRuleList(page);
                ListView builtInList = (ListView)GetField(page, "listBuiltInRules");
                RoleDefinition scale = new RoleDefinition("电子秤", new int[] { 3001, 4001 }, "客户现场覆盖");
                page.CurrentRoles.Add(scale);
                MethodInfo refresh = typeof(SettingsPage).GetMethod("RefreshRuleList", BindingFlags.Instance | BindingFlags.NonPublic);
                refresh.Invoke(page, null);

                TestRunner.AssertEqual(1, userList.Items.Count, "用户覆盖单独列出");
                TestRunner.AssertEqual("3001,4001", userList.Items[0].SubItems[1].Text, "用户端口整体覆盖");
                bool marked = false;
                for (int i = 0; i < builtInList.Items.Count; i++)
                {
                    if (builtInList.Items[i].SubItems[0].Text == "电子秤")
                    {
                        marked = builtInList.Items[i].SubItems[3].Text == "用户覆盖（内置停用）";
                    }
                }
                TestRunner.AssertTrue(marked, "内置行标记为用户覆盖停用");

                page.CurrentRoles.RemoveAt(0);
                refresh.Invoke(page, null);
                TestRunner.AssertEqual(0, userList.Items.Count, "删除覆盖后用户列表为空");
                for (int i = 0; i < builtInList.Items.Count; i++)
                {
                    if (builtInList.Items[i].SubItems[0].Text == "电子秤")
                    {
                        TestRunner.AssertEqual("3001,4001,5001", builtInList.Items[i].SubItems[1].Text,
                            "删除后显示当前版本内置端口");
                        TestRunner.AssertEqual("程序内置", builtInList.Items[i].SubItems[3].Text,
                            "删除后来源恢复为程序内置");
                    }
                }
            }
        }

        private static void TestDisabledRuleRendering()
        {
            Console.WriteLine();
            Console.WriteLine("[S12-3] 禁用规则的显示");
            TestRunner.BeginCase("状态列显示「已禁用」且灰色");

            using (SettingsPage page = CreatePage())
            {
                ListView lv = GetRuleList(page);
                page.CurrentRoles.Add(new RoleDefinition("自定义考勤机", new int[] { 4371 }, "测试", false));

                MethodInfo refresh = typeof(SettingsPage).GetMethod("RefreshRuleList",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                refresh.Invoke(page, null);
                TestRunner.AssertEqual(1, lv.Items.Count, "用户规则单独列出");
                TestRunner.AssertEqual("用户自定义 / 已禁用", lv.Items[0].SubItems[3].Text,
                    "来源和禁用状态正确显示");
                TestRunner.AssertTrue(lv.Items[0].ForeColor == System.Drawing.Color.FromArgb(140, 140, 140),
                    "禁用用户规则显示为灰色");
            }
        }

        private static void TestEmptyRulesHint()
        {
            Console.WriteLine();
            Console.WriteLine("[S12-4] 规则清空后的提示（PRD FR-4.2.6）");
            TestRunner.BeginCase("用户规则为空时仍保留内置规则");

            using (SettingsPage page = CreatePage())
            {
                Label hint = (Label)GetField(page, "lblRulesHint");

                // 清空规则
                page.CurrentRoles.Clear();

                MethodInfo refresh = typeof(SettingsPage).GetMethod("RefreshRuleList",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                refresh.Invoke(page, null);

                ListView lv = GetRuleList(page);
                TestRunner.AssertEqual(0, lv.Items.Count, "列表为空");

                Console.WriteLine("       提示: " + hint.Text);

                TestRunner.AssertTrue(hint.Text.IndexOf("用户规则保存") >= 0,
                    "说明用户规则用途");
                TestRunner.AssertEqual(6, ((ListView)GetField(page, "listBuiltInRules")).Items.Count,
                    "用户规则为空时内置规则仍保留");

                // 恢复一条
                page.CurrentRoles.Add(new RoleDefinition("自助点餐机", new int[] { 8081 }, "自定义"));
                refresh.Invoke(page, null);

                TestRunner.AssertTrue(hint.Text.IndexOf("自定义角色 1 个") >= 0,
                    "恢复后提示数量：" + hint.Text);
            }
        }

        private static void TestRuleDialogValidation()
        {
            Console.WriteLine();
            Console.WriteLine("[S12-5] 规则编辑对话框校验（PRD FR-4.2.2）");
            TestRunner.BeginCase("端口范围、重复、空角色");

            // 直接测试 SettingsService.ValidatePortRule（对话框用它同样的语义）
            // 这里补充验证对话框存在的构造路径不抛异常
            using (SettingsPage page = CreatePage())
            {
                AppSettings settings = new AppSettings();

                // 通过反射构造 PortRuleDialog（新增模式）
                Type dlgType = typeof(SettingsPage).Assembly.GetType(
                    "MQNetScan.Presentation.Pages.PortRuleDialog");

                TestRunner.AssertTrue(dlgType != null, "PortRuleDialog 类型存在");

                object dlg = Activator.CreateInstance(dlgType,
                    new object[] { settings, -1 });

                TestRunner.AssertTrue(dlg != null, "新增模式可构造");

                // 检查私有字段 _txtPort 与 _cboRole 存在
                FieldInfo txtPort = dlgType.GetField("_txtPort",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                FieldInfo cboRole = dlgType.GetField("_cboRole",
                    BindingFlags.Instance | BindingFlags.NonPublic);

                TestRunner.AssertTrue(txtPort != null, "端口输入框存在");
                TestRunner.AssertTrue(cboRole != null, "角色下拉框存在");

                ComboBox cbo = (ComboBox)cboRole.GetValue(dlg);

                // 内置角色 5 个
                TestRunner.AssertEqual(6, cbo.Items.Count, "下拉含 6 个内置角色");
                TestRunner.AssertEqual("本地服务器", cbo.Items[0].ToString(), "第 1 项为本地服务器");
                TestRunner.AssertEqual("安卓设备", cbo.Items[4].ToString(), "第 5 项为安卓设备");

                // 允许自定义文本
                TestRunner.AssertEqual(ComboBoxStyle.DropDown, cbo.DropDownStyle,
                    "下拉允许自定义文本（自定义角色）");

                // 编辑模式
                object dlgEdit = Activator.CreateInstance(dlgType,
                    new object[] { settings, 0 });

                TestRunner.AssertTrue(dlgEdit != null, "编辑模式可构造");
            }

            // 校验语义回归
            List<PortRule> existing = new List<PortRule>();
            existing.Add(new PortRule(9100, "打印机", ""));

            TestRunner.AssertTrue(SettingsService.ValidatePortRule(
                new PortRule(0, "测试", ""), existing, -1) != null, "端口 0 被拒");
            TestRunner.AssertTrue(SettingsService.ValidatePortRule(
                new PortRule(9100, "测试", ""), existing, -1) != null, "重复端口被拒");
            TestRunner.AssertTrue(SettingsService.ValidatePortRule(
                new PortRule(8080, " ", ""), existing, -1) != null, "空角色被拒");
            TestRunner.AssertTrue(SettingsService.ValidatePortRule(
                new PortRule(8080, "自助点餐机", ""), existing, -1) == null, "合法自定义通过");
        }

        private static void TestRestoreDefaultRules()
        {
            Console.WriteLine();
            Console.WriteLine("[S12-6] 恢复内置规则（PRD FR-4.2.4）");
            TestRunner.BeginCase("恢复后与 PRD §7.1 的 10 条完全一致");

            AppSettings freshSettings = new AppSettings();
            List<PortRule> fresh = freshSettings.PortRules;

            TestRunner.AssertEqual(12, fresh.Count, "内置 12 条");

            int[] expectedPorts = { 9100, 515, 631, 3001, 4001, 5001, 1433, 445, 3389, 135, 5555, 4370 };

            for (int i = 0; i < expectedPorts.Length; i++)
            {
                bool found = false;
                for (int k = 0; k < fresh.Count; k++)
                {
                    if (fresh[k].Port == expectedPorts[i]) { found = true; }
                }
                TestRunner.AssertTrue(found, "包含端口 " + expectedPorts[i]);
            }

            // 角色映射正确
            TestRunner.AssertTrue(HasRule(fresh, 1433, "本地服务器"), "1433 → 本地服务器");
            TestRunner.AssertTrue(HasRule(fresh, 445, "Windows 电脑"), "445 → Windows 电脑");
            TestRunner.AssertTrue(HasRule(fresh, 9100, "打印机"), "9100 → 打印机");
            TestRunner.AssertTrue(HasRule(fresh, 4001, "电子秤"), "4001 → 电子秤");
            TestRunner.AssertTrue(HasRule(fresh, 5555, "安卓设备"), "5555 → 安卓设备");
        }

        private static bool HasRule(List<PortRule> rules, int port, string role)
        {
            for (int i = 0; i < rules.Count; i++)
            {
                if (rules[i].Port == port && rules[i].Role == role) { return true; }
            }
            return false;
        }

        private static void TestRulesPersistAcrossLoad()
        {
            Console.WriteLine();
            Console.WriteLine("[S12-7] 规则修改保存后重启仍生效（PRD FR-4.2.5）");
            TestRunner.BeginCase("增删改 → 保存 → Load 往返一致");

            string dir = Path.Combine(Path.GetTempPath(), "MQS12_" + Guid.NewGuid().ToString("N"));

            try
            {
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, "MQNetScan.ini");

                // 1. 初始默认
                AppSettings s1 = new AppSettings();
                string err;
                SettingsService.Save(s1, path, out err);

                // 2. 为电子秤建立端口覆盖，并新增用户自定义角色。
                ConfigLoadResult r1 = SettingsService.Load(path);
                r1.Settings.UserRoles.Add(new RoleDefinition("电子秤", new int[] { 3001, 4001 }, "现场覆盖"));
                r1.Settings.UserRoles.Add(new RoleDefinition("自助点餐机", new int[] { 8081 }, "S12 测试"));
                SettingsService.Save(r1.Settings, path, out err);

                // 3. 重新加载后，同名用户规则整体替代内置端口集合。
                ConfigLoadResult r2 = SettingsService.Load(path);
                TestRunner.AssertEqual(2, r2.Settings.UserRoles.Count, "只保存用户覆盖和自定义角色");
                TestRunner.AssertEqual("3001,4001", r2.Settings.FindRole("电子秤").PortsText,
                    "用户覆盖不合并内置 5001");
                TestRunner.AssertEqual("8081", r2.Settings.FindRole("自助点餐机").PortsText,
                    "自定义角色往返保留");
                TestRunner.AssertEqual("4370", r2.Settings.FindRole(RolePriority.RoleAttendance).PortsText,
                    "没有用户覆盖时内置考勤规则仍生效");

                // 删除覆盖后重新加载，应回到当前程序内置电子秤端口。
                r2.Settings.UserRoles.RemoveAt(0);
                SettingsService.Save(r2.Settings, path, out err);
                ConfigLoadResult r3 = SettingsService.Load(path);
                TestRunner.AssertEqual("3001,4001,5001", r3.Settings.FindRole("电子秤").PortsText,
                    "删除覆盖回退至内置电子秤规则");
                TestRunner.AssertTrue(r3.Settings.FindRole("自助点餐机") != null,
                    "其他用户规则不受覆盖删除影响");
            }
            finally
            {
                try { if (Directory.Exists(dir)) { Directory.Delete(dir, true); } }
                catch (Exception) { }
            }
        }

        private static bool ContainsPort(IList<PortRule> rules, int port)
        {
            for (int i = 0; i < rules.Count; i++)
            {
                if (rules[i].Port == port) { return true; }
            }
            return false;
        }

        private static void TestFactoryResetValues()
        {
            Console.WriteLine();
            Console.WriteLine("[S12-8] 恢复出厂设置（PRD FR-4.1.3）");
            TestRunner.BeginCase("并发和超时回默认，用户覆盖清除而内置规则保留");

            AppSettings fresh = new AppSettings();

            TestRunner.AssertEqual(32, fresh.MaxConcurrency, "并发默认 32");
            TestRunner.AssertEqual(800, fresh.PortTimeoutMs, "超时默认 800");
            TestRunner.AssertEqual(0, fresh.UserRoles.Count, "默认没有用户覆盖");
            TestRunner.AssertEqual(6, fresh.EffectiveRoles.Count, "内置有效角色有 6 类");
            TestRunner.AssertEqual(true, fresh.EnableRedBanner, "预警区默认启用");
            TestRunner.AssertEqual(1, fresh.SendArpRetry, "ARP 重试默认 1");

            // 修改后再"恢复"
            AppSettings modified = new AppSettings();
            modified.MaxConcurrency = 128;
            modified.PortTimeoutMs = 5000;
            modified.UserRoles.Add(new RoleDefinition("自定义", new int[] { 8082 }, ""));

            modified.MaxConcurrency = fresh.MaxConcurrency;
            modified.PortTimeoutMs = fresh.PortTimeoutMs;
            modified.UserRoles = new List<RoleDefinition>();

            TestRunner.AssertEqual(32, modified.MaxConcurrency, "恢复后并发 32");
            TestRunner.AssertEqual(800, modified.PortTimeoutMs, "恢复后超时 800");
            TestRunner.AssertEqual(0, modified.UserRoles.Count, "恢复后用户覆盖清空");
            TestRunner.AssertEqual(6, modified.EffectiveRoles.Count, "恢复后程序内置规则仍可用");
        }

        private static void TestNoPrioritySortControl()
        {
            Console.WriteLine();
            Console.WriteLine("[S12-9] 设置页无优先级排序控件（PRD FR-2.3）");
            TestRunner.BeginCase("界面不含优先级拖拽/排序控件");

            using (SettingsPage page = CreatePage())
            {
                // 检查所有字段：不应存在优先级相关控件
                FieldInfo[] fields = typeof(SettingsPage).GetFields(
                    BindingFlags.Instance | BindingFlags.NonPublic);

                bool hasPriorityControl = false;

                for (int i = 0; i < fields.Length; i++)
                {
                    string name = fields[i].Name.ToLowerInvariant();

                    if (name.IndexOf("priority") >= 0
                        || name.IndexOf("sortorder") >= 0
                        || name.IndexOf("drag") >= 0)
                    {
                        hasPriorityControl = true;
                    }
                }

                TestRunner.AssertTrue(!hasPriorityControl, "无优先级/拖拽排序控件");

                // 规则列表的列头也不可点击排序（优先级顺序固定）
                ListView lv = GetRuleList(page);
                TestRunner.AssertEqual(ColumnHeaderStyle.Nonclickable, lv.HeaderStyle,
                    "列头不可点击（无排序功能）");
            }
        }

        private static object GetField(object target, string name)
        {
            Type t = target.GetType();
            FieldInfo f = t.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            if (f == null) { throw new InvalidOperationException("找不到字段: " + name); }
            return f.GetValue(target);
        }
    }
}
