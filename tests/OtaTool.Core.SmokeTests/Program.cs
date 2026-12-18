using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using OtaTool.Core.Analysis;
using OtaTool.Core.Execution;
using OtaTool.Core.Diff;
using OtaTool.Core.Discovery;
using OtaTool.Core.Http;
using OtaTool.Core.Mqtt;
using OtaTool.Core.Models;
using OtaTool.Core.Protocols;
using OtaTool.Core.Publishing;
using OtaTool.Core.Reports;
using OtaTool.Core.Settings;

var workspace = Path.Combine(Path.GetTempPath(), "ota-tool-smoke", Guid.NewGuid().ToString("N"));

try
{
    Directory.CreateDirectory(workspace);
    await IpmTests.RunAsync(workspace);
    VerifyDefaultExternalMqttSettings();
    VerifyStaticResourceReferences();
    VerifyReadOnlyRunBindings();
    VerifyPatchCenterWorkflow();
    VerifyPublishedPatchKeys();
    VerifyWindowChromeWorkAreaBounds();
    VerifyStatusPanelLayout();
    VerifyFunctionalPanelLayout();
    VerifyUpdateWindowBindings();
    VerifyUpgradeQualityAssessment();
    VerifyNodeTypePresentation();
    VerifyStageApplicability();
    VerifyGeneratedMetadataPresentation();
    VerifyProtocolIdentifierFormatting();
    VerifyNodeTargetCoverage();
    VerifyPatchCenterTitleCapitalization();
    VerifyMqttConfigurationTabs();
    await VerifyPatchAndTaskRulesAsync(workspace);
    await VerifySettingsPersistenceAsync(workspace);
    await VerifyHttpRangeServerAsync(workspace);
    await VerifyEmbeddedBrokerAndMqttClientAsync();
    await VerifyMqttReconnectLifecycleAsync();
    await VerifyProtocolCodecAndRunnerAsync(workspace);
    await VerifyDeviceDiscoveryAsync();
    await VerifyCycleRunnerAsync(workspace);
    VerifyTestPlanVersionProjection();
    await VerifyTestPlanRunnerAsync(workspace);
    await VerifyReportsAsync(workspace);
    await VerifyNativePatchVerifierAsync(workspace);
    await VerifyDiffManifestGateAsync(workspace);
    Console.WriteLine("全部核心冒烟测试通过。");
}
catch (Exception exception)
{
    Console.Error.WriteLine($"核心冒烟测试失败：{exception}");
    Environment.ExitCode = 1;
}
finally
{
    try
    {
        if (Directory.Exists(workspace)) Directory.Delete(workspace, recursive: true);
    }
    catch (Exception exception)
    {
        Console.Error.WriteLine($"清理冒烟测试临时目录失败：{exception.Message}");
        Environment.ExitCode = 1;
    }
}

static void VerifyPublishedPatchKeys()
{
    const string hash = "0123456789abcdef";
    var first = PublishedPatchKeyBuilder.Build(
        "example.com", 22, "/download/", "https://example.com/download/", @"D:\patch\node-v1-to-v2-100.patch", hash);
    var sameTarget = PublishedPatchKeyBuilder.Build(
        "example.com", 22, "/download", "https://example.com/download", @"D:\other\node-v1-to-v2-100.patch", hash);
    var timestampedTarget = PublishedPatchKeyBuilder.Build(
        "example.com", 22, "/download", "https://example.com/download", @"D:\patch\node-v1-to-v2-101.patch", hash);
    var changedContent = PublishedPatchKeyBuilder.Build(
        "example.com", 22, "/download", "https://example.com/download", @"D:\patch\node-v1-to-v2-100.patch", "fedcba9876543210");

    Assert(first == sameTarget, "相同发布目标、文件名和内容应识别为同一次发布。");
    Assert(first != timestampedTarget, "内容相同但时间戳文件名不同的 Patch 必须允许分别发布。");
    Assert(first != changedContent, "文件名相同但内容变化的 Patch 必须允许重新发布覆盖。");
}

static void VerifyStageApplicability()
{
    Assert(OtaStagePolicy.IsApplicable(DeviceType.Gateway, "PROGRAM")
        && !OtaStagePolicy.IsApplicable(DeviceType.Gateway, "PREPARE")
        && !OtaStagePolicy.IsApplicable(DeviceType.Gateway, "COMMIT"),
        "网关升级只应显示网关本地执行的有效阶段。");
    Assert(OtaStagePolicy.IsApplicable(DeviceType.Sync, "REPAIR")
        && !OtaStagePolicy.IsApplicable(DeviceType.Sync, "VERIFY"),
        "同步拓展器升级阶段筛选错误。");
    Assert(OtaStagePolicy.IsApplicable(DeviceType.Async, "BOOT_VERIFY")
        && !OtaStagePolicy.IsApplicable(DeviceType.Async, "COMMIT"),
        "异步拓展器升级阶段筛选错误。");
    Assert(OtaStagePolicy.IsApplicable(DeviceType.Node, "COMMIT")
        && OtaStagePolicy.IsApplicable(DeviceType.Node, "BOOT_VERIFY"),
        "Node 升级应显示完整下游闭环阶段。");
    Assert(OtaStagePolicy.IsApplicable(DeviceType.Gateway, "FUTURE_STAGE"),
        "未知的新协议阶段不应被静默隐藏。");
}

static void VerifyProtocolIdentifierFormatting()
{
    Assert(ProtocolIdentifierFormatter.Format((ushort)51901) == "51901（0xCABD）"
        && ProtocolIdentifierFormatter.Format((ushort)981) == "981（0x03D5）"
        && ProtocolIdentifierFormatter.Format(0x80000039u) == "2147483705（0x80000039）",
        "Extender、Async 地址和 Node ID 应统一显示十进制及大写十六进制。");
}

static void VerifyNodeTargetCoverage()
{
    var complete = NodeTargetCoveragePolicy.Check(
        [1001U, 1002U],
        [new OtaExtenderTarget("1001", ["11"]), new OtaExtenderTarget("1002", ["22"])]);
    Assert(complete.IsValid, "每个已选 Extender 都有 Node 目标时应允许升级。");

    var missing = NodeTargetCoveragePolicy.Check(
        [1001U, 1002U],
        [new OtaExtenderTarget("1001", ["11"]), new OtaExtenderTarget("1002", [])]);
    Assert(!missing.IsValid && missing.MissingExtenderIds.SequenceEqual([1002U]),
        "已选 Extender 没有在线 Node 时必须阻止升级。");

    var stale = NodeTargetCoveragePolicy.Check(
        [1001U],
        [new OtaExtenderTarget("1001", ["11"]), new OtaExtenderTarget("1002", ["22"])]);
    Assert(!stale.IsValid && stale.UnexpectedExtenderIds.SequenceEqual([1002U]),
        "未勾选 Extender 的残留 Node 目标必须阻止升级。");
}

static void VerifyStaticResourceReferences()
{
    var assetDirectory = Path.Combine(AppContext.BaseDirectory, "TestAssets");
    var xamlFiles = new[]
    {
        Path.Combine(assetDirectory, "App.xaml"),
        Path.Combine(assetDirectory, "MainWindow.xaml"),
        Path.Combine(assetDirectory, "UpdateWindow.xaml"),
    };
    var xaml = string.Join(Environment.NewLine, xamlFiles.Select(File.ReadAllText));
    var definedKeys = System.Text.RegularExpressions.Regex.Matches(
            xaml,
            "x:Key=\"(?<key>[^\"]+)\"")
        .Select(match => match.Groups["key"].Value)
        .ToHashSet(StringComparer.Ordinal);
    var referencedKeys = System.Text.RegularExpressions.Regex.Matches(
            xaml,
            "\\{StaticResource\\s+(?<key>[^}\\s,]+)")
        .Select(match => match.Groups["key"].Value)
        .ToHashSet(StringComparer.Ordinal);
    var missingKeys = referencedKeys.Where(key => !definedKeys.Contains(key)).Order().ToArray();

    Assert(
        missingKeys.Length == 0,
        $"XAML references undefined StaticResource keys: {string.Join(", ", missingKeys)}");
}

static void VerifyPatchCenterWorkflow()
{
    var assetDirectory = Path.Combine(AppContext.BaseDirectory, "TestAssets");
    var xaml = File.ReadAllText(Path.Combine(assetDirectory, "PatchPage.xaml"));
    var mainWindow = File.ReadAllText(Path.Combine(assetDirectory, "MainWindow.xaml"));
    var viewModel = File.ReadAllText(Path.Combine(assetDirectory, "MainWindowViewModel.cs"));

    Assert(
        xaml.Contains("ItemsSource=\"{Binding PatchCatalog}\"", StringComparison.Ordinal)
        && xaml.Contains("Text=\"{Binding PublishState}\"", StringComparison.Ordinal)
        && !xaml.Contains("导入 Patch 验证", StringComparison.Ordinal)
        && !xaml.Contains("TestPatchRestoreCommand", StringComparison.Ordinal)
        && !viewModel.Contains("TestPatchRestoreAsync", StringComparison.Ordinal)
        && viewModel.Contains("Patch 缺少同名 .json 清单，无法导入", StringComparison.Ordinal),
        "Patch 详情应保留，但手动导入验证入口必须移除，外部 Patch 改为强制携带有效 JSON 清单。");
    Assert(
        mainWindow.Contains("<StackPanel Margin=\"0,14,0,0\" Orientation=\"Horizontal\"><CheckBox Content=\"公网连接使用 TLS\"", StringComparison.Ordinal)
        && mainWindow.Contains("<CheckBox Margin=\"18,0,0,0\" Content=\"允许不受信任证书（仅测试）\"", StringComparison.Ordinal)
        && xaml.Contains("<Grid Margin=\"0,7,0,0\">", StringComparison.Ordinal)
        && xaml.Contains("<TextBlock Style=\"{StaticResource FieldLabel}\" Text=\"用户名\" />", StringComparison.Ordinal)
        && xaml.Contains("<TextBlock Style=\"{StaticResource FieldLabel}\" Text=\"密码\" />", StringComparison.Ordinal),
        "MQTT TLS 选项及公网发布用户名/密码应横向排列，避免全屏下出现无必要滚动条。");
    Assert(
        xaml.Contains("IsChecked=\"{Binding IsSelectedForPublish, Mode=TwoWay, UpdateSourceTrigger=PropertyChanged}\"", StringComparison.Ordinal)
        && xaml.Contains("取消勾选不会删除源文件", StringComparison.Ordinal)
        && xaml.Contains("SelectionMode=\"Extended\"", StringComparison.Ordinal)
        && xaml.Contains("Value=\"{Binding IsSelectedForPublish, Mode=TwoWay}\"", StringComparison.Ordinal)
        && xaml.Contains("Text=\"{Binding SequenceDisplay, Mode=OneWay}\"", StringComparison.Ordinal)
        && xaml.Contains("Text=\"{Binding PatchCatalogCountSummary}\"", StringComparison.Ordinal)
        && viewModel.Contains("public string PatchCatalogCountSummary", StringComparison.Ordinal)
        && viewModel.Contains("OnPropertyChanged(nameof(PatchCatalogCountSummary));", StringComparison.Ordinal)
        && viewModel.Contains(".Where(item => item.IsSelectedForPublish)", StringComparison.Ordinal)
        && viewModel.Contains("patch.IsSelectedForPublish = false;", StringComparison.Ordinal)
        && viewModel.Contains("public sealed class PatchSelection : ObservableObject", StringComparison.Ordinal),
        "Patch 详情应显示序号和总数，并通过 Ctrl/Shift 或勾选框批量选择待发布文件；发布成功后清除选择但不得删除源文件。");
    var repeatedPublishStart = viewModel.IndexOf("if (unpublishedPatches.Length == 0)", StringComparison.Ordinal);
    var repeatedPublishEnd = viewModel.IndexOf("var patchDetails", repeatedPublishStart, StringComparison.Ordinal);
    Assert(
        repeatedPublishStart >= 0
        && repeatedPublishEnd > repeatedPublishStart
        && !viewModel[repeatedPublishStart..repeatedPublishEnd].Contains("IsSelectedForPublish = false", StringComparison.Ordinal)
        && viewModel[repeatedPublishStart..repeatedPublishEnd].Contains("ShowInformationDialog", StringComparison.Ordinal)
        && viewModel[repeatedPublishStart..repeatedPublishEnd].Contains("当前勾选状态已保留", StringComparison.Ordinal),
        "重复发布未变化的 Patch 时应保留勾选，并在当前界面提供明确反馈。");
    Assert(
        System.Text.RegularExpressions.Regex.Matches(xaml, "VerticalScrollBarVisibility=\"Visible\"").Count >= 3
        && xaml.Contains("MaxHeight=\"240\"", StringComparison.Ordinal)
        && xaml.Contains("Margin=\"0,0,12,6\"", StringComparison.Ordinal),
        "Patch columns must reserve scrollbar gutters and keep the final catalog item fully visible.");
    Assert(
        xaml.Contains("Content=\"Patch 制作\"", StringComparison.Ordinal)
        && xaml.Contains("Command=\"{Binding GeneratePatchCommand}\"", StringComparison.Ordinal)
        && xaml.Contains("IsEnabled=\"{Binding CanGeneratePatch}\"", StringComparison.Ordinal)
        && xaml.Contains("Text=\"{Binding PatchStatus, Mode=OneWay}\"", StringComparison.Ordinal)
        && xaml.Contains("Text=\"{Binding PatchOperationStatusText, Mode=OneWay}\"", StringComparison.Ordinal)
        && xaml.Contains("Text=\"{Binding PublishConnectionTestStatus, Mode=OneWay}\"", StringComparison.Ordinal)
        && xaml.Contains("Text=\"{Binding PublishStatus, Mode=OneWay}\"", StringComparison.Ordinal)
        && mainWindow.Contains("Text=\"{Binding PublishStatus, Mode=OneWay}\"", StringComparison.Ordinal)
        && viewModel.Contains("public bool CanGeneratePatch", StringComparison.Ordinal)
        && viewModel.Contains("public string PatchOperationStatusText", StringComparison.Ordinal)
        && viewModel.Contains("OnPropertyChanged(nameof(CanGeneratePatch));", StringComparison.Ordinal),
        "Patch generation must stay disabled until valid A/B firmware is imported and must expose operation feedback.");
    Assert(
        viewModel.Contains("完整 APP 镜像|*.bin", StringComparison.Ordinal)
        && viewModel.Contains("完整 .bin 镜像仅支持网关或 IPM MCU 升级", StringComparison.Ordinal),
        "Existing upgrade-file import must accept Gateway full images in both protocol modes.");
    Assert(
        viewModel.Contains("缺少有效 JSON 清单的历史 Patch 仍显示在详情列表中", StringComparison.Ordinal)
        && viewModel.Contains("item.IsFullImage", StringComparison.Ordinal)
        && viewModel.Contains("selectedDeviceType == item.OtaDeviceType", StringComparison.Ordinal)
        && viewModel.Contains("!SupportsModernOta || item.ManifestVerified", StringComparison.Ordinal)
        && viewModel.Contains("item.OtaDeviceType == selectedDeviceType", StringComparison.Ordinal),
        "EcoLink choices must accept Gateway full images while differential patches remain verified and match the selected device type.");
    var nativeGate = viewModel.IndexOf("engine.VerifyAsync(oldImagePath, patchPath, newImagePath)", StringComparison.Ordinal);
    Assert(
        nativeGate >= 0
        && viewModel.Contains("已制作并通过原生还原验证", StringComparison.Ordinal)
        && viewModel.Contains("PatchCapacityPolicy.Check", StringComparison.Ordinal)
        && !viewModel.Contains("RunOtaToolPatchTestAsync", StringComparison.Ordinal)
        && !viewModel.Contains("OTA_TOOL.exe", StringComparison.Ordinal),
        "Patch 制作必须通过原生还原及容量校验，且不得再依赖 OTA_TOOL 或 UI Automation。");
}

static void VerifyWindowChromeWorkAreaBounds()
{
    var source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestAssets", "MainWindow.xaml.cs"));
    var xaml = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestAssets", "MainWindow.xaml"));
    var viewModel = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestAssets", "MainWindowViewModel.cs"));
    Assert(
        source.Contains("WmGetMinMaxInfo", StringComparison.Ordinal)
        && source.Contains("MonitorFromWindow", StringComparison.Ordinal)
        && source.Contains("monitorInfo.WorkArea", StringComparison.Ordinal),
        "Custom window maximize handling must constrain the window to the current monitor work area.");
    Assert(source.Contains("FitWindowToCurrentWorkArea(windowHandle);", StringComparison.Ordinal)
        && source.Contains("VisualTreeHelper.GetDpi(this)", StringComparison.Ordinal)
        && source.Contains("CompactLayoutWidth = 1400", StringComparison.Ordinal)
        && source.Contains("ShortLayoutHeight = 820", StringComparison.Ordinal)
        && source.Contains("ApplyResponsiveLayout();", StringComparison.Ordinal)
        && xaml.Contains("MinWidth=\"900\" MinHeight=\"560\"", StringComparison.Ordinal)
        && xaml.Contains("SizeChanged=\"OnWindowSizeChanged\"", StringComparison.Ordinal)
        && xaml.Contains("DpiChanged=\"OnWindowDpiChanged\"", StringComparison.Ordinal),
        "窗口应按当前显示器工作区与 DPI 限制启动尺寸，并在窗口尺寸或 DPI 改变时重新应用响应式布局。");
    Assert(source.Contains("protected override void OnClosing(CancelEventArgs eventArgs)", StringComparison.Ordinal)
        && source.Contains("viewModel.RequestCloseApplicationConfirmation()", StringComparison.Ordinal)
        && source.Contains("viewModel.CloseApplicationRequested += OnCloseApplicationRequested;", StringComparison.Ordinal)
        && viewModel.Contains("PatchDialogAction.CloseApplication", StringComparison.Ordinal)
        && viewModel.Contains("\"升级任务仍在进行\"", StringComparison.Ordinal)
        && viewModel.Contains("\"仍然关闭\"", StringComparison.Ordinal),
        "存在活动升级或循环等待时，关闭窗口必须使用应用内统一样式确认弹框。 ");
    Assert(source.Contains("IsGlobalLogAtEnd(textBox) && eventArgs.Delta < 0", StringComparison.Ordinal)
        && source.Contains("if (IsGlobalLogAtEnd(textBox)) _followGlobalLog = true;", StringComparison.Ordinal)
        && xaml.Contains("滚回底部自动跟随", StringComparison.Ordinal),
        "全局日志在底部向下滚动时应保持自动跟随，向上离开后暂停，滚回底部后自动恢复跟随。");
}

static void VerifyDefaultExternalMqttSettings()
{
    var settings = new AppSettings();
    Assert(settings.MqttHost == "117.172.29.2" && settings.MqttPort == 36106, "公网 MQTT 默认地址或端口错误。");
}

static void VerifyReadOnlyRunBindings()
{
    var xamlPaths = new[]
    {
        Path.Combine(AppContext.BaseDirectory, "TestAssets", "MainWindow.xaml"),
        Path.Combine(AppContext.BaseDirectory, "TestAssets", "PatchPage.xaml"),
    };
    var bindingCount = 0;
    foreach (var xamlPath in xamlPaths)
    {
        var xaml = File.ReadAllText(xamlPath);
        var bindings = System.Text.RegularExpressions.Regex.Matches(
            xaml,
            "<Run(?:\\s+[^>]*)?\\s+Text=\"\\{Binding(?<binding>[^}\"]*)}\"");
        bindingCount += bindings.Count;
        foreach (System.Text.RegularExpressions.Match match in bindings)
        {
            Assert(
                match.Groups["binding"].Value.Contains("Mode=OneWay", StringComparison.Ordinal),
                $"{Path.GetFileName(xamlPath)} 的 Run.Text 数据绑定必须显式使用 OneWay，当前绑定：{match.Value}");
        }
    }
    Assert(bindingCount > 0, "未找到需要检查的 Run.Text 数据绑定。");
}

static void VerifyStatusPanelLayout()
{
    var xamlPath = Path.Combine(AppContext.BaseDirectory, "TestAssets", "MainWindow.xaml");
    var xaml = File.ReadAllText(xamlPath);
    var patchPage = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestAssets", "PatchPage.xaml"));
    var viewModel = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestAssets", "MainWindowViewModel.cs"));
    var codeBehind = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestAssets", "MainWindow.xaml.cs"));
    var appCodeBehind = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestAssets", "App.xaml.cs"));
    var appDialog = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestAssets", "AppMessageDialog.xaml"));
    var appDialogCodeBehind = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestAssets", "AppMessageDialog.xaml.cs"));
    var updateWindowCodeBehind = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestAssets", "UpdateWindow.xaml.cs"));
    var nativeWindowShadow = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestAssets", "NativeWindowShadow.cs"));
    Assert(!xaml.Contains("Opacity=\"0\"", StringComparison.Ordinal)
        && codeBehind.Contains("await viewModel.Initialization;", StringComparison.Ordinal)
        && !codeBehind.Contains("Opacity = 1;", StringComparison.Ordinal)
        && viewModel.Contains("ApplyMode(restoreSelectedPage: false);", StringComparison.Ordinal)
        && viewModel.Contains("private void ApplyMode(bool restoreSelectedPage = true)", StringComparison.Ordinal)
        && viewModel.Contains("_startupSettings = LoadStartupSettings();", StringComparison.Ordinal)
        && viewModel.Contains("ApplyStartupShellSettings(_startupSettings);", StringComparison.Ordinal)
        && viewModel.Contains("await LoadSettingsAsync(_startupSettings);", StringComparison.Ordinal),
        "主窗口应立即显示，并在每次启动时固定进入 MQTT 配置页面。");
    Assert(xaml.Contains("Header=\"阶段时间线\" IsExpanded=\"True\"", StringComparison.Ordinal),
        "阶段时间线应默认展开。");
    Assert(xaml.Contains("Header=\"{Binding SubtasksTitle}\" IsExpanded=\"True\"", StringComparison.Ordinal),
        "Extender 子任务应默认展开。");
    Assert(!xaml.Contains("<ItemsControl Margin=\"0,10,0,0\" ItemsSource=\"{Binding GatewayStages}\"", StringComparison.Ordinal),
        "重复的阶段概览轴应移除。");
    Assert(xaml.Contains("Text=\"{Binding DisplayStage}\"", StringComparison.Ordinal)
        && xaml.Contains("Value=\"{Binding ProgressPercent, Mode=OneWay}\"", StringComparison.Ordinal),
        "阶段时间线应显示中文阶段名称和确定进度。");
    Assert(xaml.Contains("Text=\"升级状态机\"", StringComparison.Ordinal)
        && !xaml.Contains("Text=\"升级状态确认\"", StringComparison.Ordinal),
        "右侧状态区域应统一命名为升级状态机。");
    Assert(xaml.Contains("Text=\"正向升级包\"", StringComparison.Ordinal)
        && xaml.Contains("Text=\"反向升级包\"", StringComparison.Ordinal)
        && xaml.Contains("Text=\"将当前配置添加到升级任务队列\"", StringComparison.Ordinal)
        && xaml.Contains("Content=\"添加正向任务\"", StringComparison.Ordinal)
        && xaml.Contains("Command=\"{Binding AddForwardPlanItemCommand}\"", StringComparison.Ordinal)
        && xaml.Contains("Content=\"添加反向任务\"", StringComparison.Ordinal)
        && xaml.Contains("Command=\"{Binding AddReversePlanItemCommand}\"", StringComparison.Ordinal)
        && xaml.Contains("Content=\"添加循环任务\"", StringComparison.Ordinal)
        && xaml.Contains("Command=\"{Binding AddCyclePlanItemCommand}\"", StringComparison.Ordinal)
        && !xaml.Contains("Command=\"{Binding StartForwardTaskCommand}\"", StringComparison.Ordinal)
        && !xaml.Contains("Command=\"{Binding StartReverseTaskCommand}\"", StringComparison.Ordinal)
        && !xaml.Contains("Command=\"{Binding StartCycleCommand}\"", StringComparison.Ordinal),
        "正向、反向和循环升级都应先加入升级任务队列，不能从界面直接启动。");
    Assert(!viewModel.Contains("selectedExtenders.Select(id => new OtaExtenderTarget(id, []))", StringComparison.Ordinal)
        && viewModel.Contains("var hasExplicitNodeCandidates = configured.Count > 0;", StringComparison.Ordinal)
        && viewModel.Contains("执行时只复核这些节点的在线状态、类型、版本和 RSSI，不会自动扩展目标", StringComparison.Ordinal)
        && viewModel.Contains("个已选 Node", StringComparison.Ordinal),
        "Node 动态任务必须保存已勾选 Node ID，执行时只复核候选节点，不得扩展为同 Extender 下全部匹配节点。");
    Assert(viewModel.Contains("ValidateSelectedNodeTypesForPlanItem", StringComparison.Ordinal)
        && viewModel.Contains("已勾选的 Node 类型与当前任务不一致", StringComparison.Ordinal),
        "添加 Node 任务时必须阻止异类型节点混入当前勾选结果，并列出具体设备。");
    Assert(viewModel.Contains("ValidateSelectedNodeVersionsForPlanItem", StringComparison.Ordinal)
        && viewModel.Contains("个起始版本不匹配", StringComparison.Ordinal)
        && viewModel.Contains("Patch 要求", StringComparison.Ordinal)
        && viewModel.Contains("GroupBy(item => item.ExtenderId)", StringComparison.Ordinal)
        && viewModel.Contains("当前 {version}：Node {nodes}", StringComparison.Ordinal),
        "添加 Node 任务时必须阻止起始版本不一致的已勾选节点，并按 Extender 和当前版本紧凑列出错误节点。");
    Assert(xaml.Contains("<Grid Margin=\"0,20,0,0\">", StringComparison.Ordinal)
        && xaml.Contains("<ColumnDefinition Width=\"1.25*\" />", StringComparison.Ordinal)
        && xaml.Contains("Text=\"升级类型\"", StringComparison.Ordinal)
        && xaml.Contains("Text=\"旧版本\"", StringComparison.Ordinal)
        && xaml.Contains("Text=\"新版本\"", StringComparison.Ordinal),
        "升级类型、旧版本和新版本应位于同一行。");
    Assert(xaml.Contains("Text=\"阶段\"", StringComparison.Ordinal)
        && xaml.Contains("Text=\"状态\"", StringComparison.Ordinal)
        && xaml.Contains("Text=\"开始时间\"", StringComparison.Ordinal)
        && xaml.Contains("Text=\"方向\"", StringComparison.Ordinal)
        && xaml.Contains("Text=\"耗时\"", StringComparison.Ordinal),
        "阶段时间线应显示列标题。");
    Assert(xaml.Contains("<Grid Grid.Column=\"5\" VerticalAlignment=\"Center\">", StringComparison.Ordinal)
        && xaml.Contains("<ProgressBar Height=\"6\" VerticalAlignment=\"Center\"", StringComparison.Ordinal),
        "阶段进度条应与所在阶段行垂直居中对齐。");
    Assert(xaml.Contains("Content=\"{Binding CancelUpgradeButtonText}\"", StringComparison.Ordinal)
        && xaml.Contains("Command=\"{Binding CancelUpgradeExecutionCommand}\"", StringComparison.Ordinal)
        && xaml.Contains("Visibility=\"{Binding PausedProgressVisibility}\"", StringComparison.Ordinal),
        "状态机应提供统一的任务/队列取消入口，并在暂停查询时显示静态提示。");
    Assert(viewModel.Contains("ApplyTerminalGatewayStageState(stateCode);", StringComparison.Ordinal)
        && viewModel.Contains("private string EffectiveState =>", StringComparison.Ordinal)
        && viewModel.Contains("IsTerminalTaskState(TaskState)", StringComparison.Ordinal)
        && viewModel.Contains("ProgressVisibility => EffectiveState.Equals", StringComparison.Ordinal)
        && viewModel.Contains("IndeterminateProgressVisibility => EffectiveState.Equals", StringComparison.Ordinal),
        "任务进入成功、失败、取消或超时终态后，阶段行不得继续显示确定或不确定进度条。");
    Assert(xaml.Contains("Text=\"{Binding UpgradeRunModeText}\"", StringComparison.Ordinal)
        && xaml.Contains("Text=\"{Binding UpgradeRunProgressText}\"", StringComparison.Ordinal)
        && xaml.Contains("Text=\"{Binding UpgradeTaskStartedAtText}\"", StringComparison.Ordinal)
        && xaml.Contains("Text=\"{Binding UpgradeTaskFinishedAtText}\"", StringComparison.Ordinal)
        && xaml.Contains("Text=\"{Binding UpgradeTaskTotalDurationText}\"", StringComparison.Ordinal)
        && viewModel.Contains("FormatUpgradeVersionDirection(prepared.PrimaryTask)", StringComparison.Ordinal)
        && viewModel.Contains("FormatUpgradeVersionDirection(task)", StringComparison.Ordinal)
        && viewModel.Contains("FormatUpgradeVersionDirection(item.Template.OldVersion, item.Template.NewVersion)", StringComparison.Ordinal)
        && viewModel.Contains("BeginUpgradeTaskTiming(_activeTestPlanReport.StartedAt);", StringComparison.Ordinal)
        && viewModel.Contains("CompleteUpgradeTaskTiming(result.OccurredAt);", StringComparison.Ordinal),
        "状态机必须显示队列任务进度、当前版本方向、整项启动时间、结束时间和不随循环轮次重置的总耗时。");
    Assert(xaml.Contains("Text=\"{Binding DisplayDuration}\"", StringComparison.Ordinal)
        && xaml.Contains("Text=\"{Binding DisplayElapsed, Mode=OneWay}\"", StringComparison.Ordinal)
        && viewModel.Contains("$\"{hours}小时{minutes}分{seconds}秒{remainderMilliseconds}毫秒\"", StringComparison.Ordinal)
        && viewModel.Contains("$\"{minutes}分{seconds}秒{remainderMilliseconds}毫秒\"", StringComparison.Ordinal)
        && viewModel.Contains("$\"{seconds}秒{remainderMilliseconds}毫秒\"", StringComparison.Ordinal)
        && viewModel.Contains("$\"{remainderMilliseconds}毫秒\"", StringComparison.Ordinal)
        && !viewModel.Contains(" min ", StringComparison.Ordinal),
        "阶段、子任务和队列总耗时应按实际时长自适应显示小时、分钟、秒和毫秒。");
    Assert(viewModel.Contains("类型不匹配", StringComparison.Ordinal)
        && viewModel.Contains("版本不匹配", StringComparison.Ordinal)
        && viewModel.Contains("RSSI 不达标", StringComparison.Ordinal)
        && viewModel.Contains("离线 Node", StringComparison.Ordinal)
        && viewModel.Contains("未返回固定 Node", StringComparison.Ordinal),
        "Node 起始条件校验失败时必须按 Extender 和 Node 明确列出类型、版本、RSSI、离线或缺失项。");
    Assert(viewModel.Contains("PatchDialogAction.CancelTask", StringComparison.Ordinal)
        && viewModel.Contains("PatchDialogAction.CancelTestPlan", StringComparison.Ordinal)
        && viewModel.Contains("\"确认取消任务\"", StringComparison.Ordinal)
        && viewModel.Contains("await CancelActiveTaskAsync();", StringComparison.Ordinal)
        && viewModel.Contains("await CancelTestPlanAsync();", StringComparison.Ordinal)
        && viewModel.Contains("public bool CanCancelTask => _runner?.HasActiveTask == true || _isCycleUpgradeRunning;", StringComparison.Ordinal),
        "统一取消入口必须根据运行方式取消单任务或整个队列，并使用应用内确认弹框。");
    Assert(!xaml.Contains("Text=\"加入测试计划\"", StringComparison.Ordinal)
        && System.Text.RegularExpressions.Regex.Matches(xaml, "Text=\"升级任务队列\"").Count == 1
        && !xaml.Contains("Content=\"执行预检\"", StringComparison.Ordinal)
        && xaml.Contains("Content=\"开始执行队列\"", StringComparison.Ordinal)
        && xaml.Contains("ItemsSource=\"{Binding TestPlanItems}\"", StringComparison.Ordinal)
        && xaml.Contains("Text=\"{Binding StartedAtText, Mode=OneWay}\"", StringComparison.Ordinal)
        && xaml.Contains("Text=\"{Binding FinishedAtText, Mode=OneWay}\"", StringComparison.Ordinal)
        && xaml.Contains("Text=\"{Binding DurationText, Mode=OneWay}\"", StringComparison.Ordinal)
        && viewModel.Contains("public string StartedAtText => _startedAt?.ToLocalTime().ToString(\"yyyy-MM-dd HH:mm:ss\")", StringComparison.Ordinal)
        && viewModel.Contains("public string FinishedAtText => _finishedAt?.ToLocalTime().ToString(\"yyyy-MM-dd HH:mm:ss\")", StringComparison.Ordinal)
        && xaml.Contains("Text=\"{Binding FailureDetail}\"", StringComparison.Ordinal)
        && xaml.Contains("Visibility=\"{Binding FailureDetailVisibility}\"", StringComparison.Ordinal)
        && xaml.Contains("Text=\"任务历史\"", StringComparison.Ordinal)
        && xaml.Contains("ItemsSource=\"{Binding SavedTestPlans}\"", StringComparison.Ordinal)
        && xaml.Contains("Content=\"导入历史\"", StringComparison.Ordinal)
        && xaml.Contains("Command=\"{Binding LoadTestPlanTemplateCommand}\"", StringComparison.Ordinal)
        && viewModel.Contains("PatchDialogAction.AddTestPlanItem", StringComparison.Ordinal)
        && viewModel.Contains("BuildTestPlanItemConfirmationMessage(template)", StringComparison.Ordinal)
        && viewModel.Contains("确认后仅加入升级任务队列，不会立即向设备发送升级请求。", StringComparison.Ordinal)
        && !xaml.Contains("DuplicatePlanItemCommand", StringComparison.Ordinal)
        && !xaml.Contains("Content=\"上移\"", StringComparison.Ordinal)
        && !xaml.Contains("Content=\"下移\"", StringComparison.Ordinal)
        && !xaml.Contains("MovePlanItemUpCommand", StringComparison.Ordinal)
        && !xaml.Contains("MovePlanItemDownCommand", StringComparison.Ordinal)
        && System.Text.RegularExpressions.Regex.Matches(xaml, "Width=\"48\" Height=\"28\"").Count == 1
        && xaml.Contains("VerticalAlignment=\"Top\" Background=\"#F1EAFE\"", StringComparison.Ordinal)
        && viewModel.Contains("private readonly OtaTestPlanRunner _testPlanRunner", StringComparison.Ordinal)
        && viewModel.Contains("var result = await _testPlanRunner.RunAsync(plan, executor);", StringComparison.Ordinal)
        && viewModel.Contains("失败原因：{_message}", StringComparison.Ordinal)
        && viewModel.Contains("SaveSuccessfulTaskHistoryAsync", StringComparison.Ordinal)
        && viewModel.Contains("ClearTestPlan(resetIdentity: true, updateStatus: false);", StringComparison.Ordinal)
        && viewModel.Contains("任务列表已自动清空，原队列已保存到任务历史", StringComparison.Ordinal)
        && viewModel.Contains("succeeded ? \"测试完成\" : \"测试结束\"", StringComparison.Ordinal)
        && !viewModel.Contains("SetMoveAvailability", StringComparison.Ordinal)
        && !viewModel.Contains("MoveTestPlanItem", StringComparison.Ordinal)
        && viewModel.Contains("VerifyTaskVersionWithRetryAsync", StringComparison.Ordinal)
        && viewModel.Contains("SaveAndExportTestPlanReportAsync", StringComparison.Ordinal),
        "升级任务队列应复用外层滚动，统一行操作和完整日期时间展示，并在开始执行时自动完成预检。 ");
    Assert(!xaml.Contains("Command=\"{Binding SelectAllCommand}\"", StringComparison.Ordinal)
        && !xaml.Contains("Command=\"{Binding ClearCommand}\"", StringComparison.Ordinal),
        "Node 分组内不应保留重复的全选和取消按钮。");
    var taskStart = xaml.IndexOf("<!-- 升级任务 -->", StringComparison.Ordinal);
    var taskEnd = xaml.IndexOf("<!-- 日志分析 -->", taskStart, StringComparison.Ordinal);
    Assert(taskStart >= 0 && taskEnd > taskStart, "未找到升级任务页面布局。");
    var taskLayout = xaml[taskStart..taskEnd];
    Assert(taskLayout.Contains("<ItemsControl Margin=\"0,10,0,0\" MinHeight=\"84\" ItemsSource=\"{Binding TestPlanItems}\">", StringComparison.Ordinal)
        && !taskLayout.Contains("MaxHeight=\"300\" ItemsSource=\"{Binding TestPlanItems}\"", StringComparison.Ordinal)
        && taskLayout.IndexOf("Text=\"任务历史\"", StringComparison.Ordinal) < taskLayout.IndexOf("ItemsSource=\"{Binding TestPlanItems}\"", StringComparison.Ordinal)
        && !taskLayout.Contains("Text=\"{Binding TargetMode, Mode=OneWay}\"", StringComparison.Ordinal)
        && taskLayout.Contains("x:Name=\"UpgradeTaskConfigurationPanel\" Style=\"{StaticResource FunctionalPanel}\"", StringComparison.Ordinal)
        && taskLayout.Contains("x:Name=\"UpgradeTaskQueuePanel\" Margin=\"0,18,0,0\" Style=\"{StaticResource FunctionalPanel}\"", StringComparison.Ordinal)
        && !taskLayout.Contains("ScrollViewer.VerticalScrollBarVisibility=\"Auto\">\n                                        <ListBox.ItemTemplate>", StringComparison.Ordinal),
        "任务历史应位于队列首项，任务行应去除重复摘要，升级配置和队列应分别成组且复用外层滚动条。");
    Assert(taskLayout.Contains("<Grid Visibility=\"{Binding TaskPageVisibility}\">", StringComparison.Ordinal)
        && System.Text.RegularExpressions.Regex.Matches(
            taskLayout,
            "<ScrollViewer[^>]*VerticalScrollBarVisibility=\"Auto\"").Count >= 2,
        "升级配置和升级状态机应分别使用独立的按需滚动区域。");
    Assert(taskLayout.Contains("x:Name=\"TaskConfigurationColumn\" Width=\"*\"", StringComparison.Ordinal)
        && taskLayout.Contains("x:Name=\"TaskLayoutGutterColumn\" Width=\"16\"", StringComparison.Ordinal)
        && taskLayout.Contains("x:Name=\"TaskStatusColumn\" Width=\"*\"", StringComparison.Ordinal)
        && taskLayout.Contains("x:Name=\"CompactTaskViewSelector\"", StringComparison.Ordinal)
        && taskLayout.Contains("Content=\"任务配置\"", StringComparison.Ordinal)
        && taskLayout.Contains("Content=\"升级状态\"", StringComparison.Ordinal)
        && codeBehind.Contains("TaskStatusScrollViewer.Visibility = _showCompactTaskStatus", StringComparison.Ordinal)
        && codeBehind.Contains("TaskLayoutGutterColumn.Width = new GridLength(0);", StringComparison.Ordinal),
        "升级任务宽屏应使用等宽双栏，紧凑屏幕应通过配置/状态切换器复用完整内容宽度。");
    Assert(taskLayout.Contains("Content=\"添加循环任务\"", StringComparison.Ordinal)
        && taskLayout.Contains("IsEnabled=\"{Binding CanModifyTestPlan}\"", StringComparison.Ordinal)
        && viewModel.Contains("if (kind == OtaTestPlanExecutionKind.Cycle && (reversePatch is null || !File.Exists(reversePatch.FilePath)))", StringComparison.Ordinal),
        "循环任务应在队列可编辑时允许加入，并在生成任务时严格校验反向 Patch 前置条件。");
    Assert(taskLayout.Contains("Text=\"循环升级设置\"", StringComparison.Ordinal)
        && taskLayout.Contains("ItemsSource=\"{Binding CycleIntervalModes}\"", StringComparison.Ordinal)
        && taskLayout.Contains("Text=\"循环次数\"", StringComparison.Ordinal)
        && taskLayout.Contains("Text=\"{Binding CycleRounds, UpdateSourceTrigger=PropertyChanged}\"", StringComparison.Ordinal)
        && System.Text.RegularExpressions.Regex.Matches(taskLayout, "<Grid Margin=\"0,9,0,0\">").Count >= 2
        && taskLayout.Contains("Text=\"{Binding CycleFixedIntervalSeconds, UpdateSourceTrigger=PropertyChanged}\"", StringComparison.Ordinal)
        && taskLayout.Contains("Text=\"{Binding CycleRandomMinimumSeconds, UpdateSourceTrigger=PropertyChanged}\"", StringComparison.Ordinal)
        && taskLayout.Contains("Text=\"{Binding CycleRandomMaximumSeconds, UpdateSourceTrigger=PropertyChanged}\"", StringComparison.Ordinal)
        && viewModel.Contains("new OtaCycleDefinition(forward, reverse, cycleRounds, cycleInterval)", StringComparison.Ordinal)
        && viewModel.Contains("cycle.Waiting +=", StringComparison.Ordinal),
        "循环升级应支持固定或自定义范围的随机秒级间隔，并在等待时更新状态机。");
    Assert(!taskLayout.Contains("Content=\"导出报告\"", StringComparison.Ordinal)
        && !taskLayout.Contains("ExportReportCommand", StringComparison.Ordinal),
        "升级任务页不应保留手动导出报告入口。");
    Assert(taskLayout.Contains("Content=\"{Binding DeviceDiscoveryButtonText}\"", StringComparison.Ordinal)
        && taskLayout.Contains("Command=\"{Binding RefreshExtendersCommand}\"", StringComparison.Ordinal)
        && taskLayout.Contains("Content=\"{Binding NodeDiscoveryButtonText}\"", StringComparison.Ordinal)
        && taskLayout.Contains("Command=\"{Binding RefreshNodesCommand}\"", StringComparison.Ordinal)
        && System.Text.RegularExpressions.Regex.Matches(taskLayout, "IsEnabled=\"\\{Binding CanRefreshDiscovery\\}\"").Count == 2
        && taskLayout.Contains("MinWidth=\"112\"", StringComparison.Ordinal)
        && taskLayout.Contains("Content=\"{Binding ExtenderSelectionToggleText}\" Command=\"{Binding ToggleExtenderSelectionCommand}\"", StringComparison.Ordinal)
        && taskLayout.Contains("Visibility=\"{Binding ExtenderTargetListVisibility}\"", StringComparison.Ordinal)
        && taskLayout.Contains("Text=\"{Binding SyncVersionDisplay}\"", StringComparison.Ordinal)
        && taskLayout.Contains("Text=\"{Binding AsyncVersionDisplay}\"", StringComparison.Ordinal)
        && taskLayout.Contains("Text=\"{Binding AsyncAddressDisplay}\"", StringComparison.Ordinal)
        && taskLayout.Contains("Text=\"{Binding ExtenderIdDisplay}\"", StringComparison.Ordinal)
        && taskLayout.Contains("Text=\"{Binding ExtenderIdDisplay, Mode=OneWay}\"", StringComparison.Ordinal)
        && taskLayout.Contains("Text=\"{Binding NodeIdDisplay, Mode=OneWay}\"", StringComparison.Ordinal)
        && taskLayout.Contains("Text=\"{Binding SyncSignalDisplay}\"", StringComparison.Ordinal)
        && taskLayout.Contains("Text=\"{Binding NodeCountDisplay}\"", StringComparison.Ordinal)
        && taskLayout.Contains("Text=\"{Binding Detail}\" TextWrapping=\"Wrap\"", StringComparison.Ordinal)
        && !taskLayout.Contains("Text=\"{Binding StatusDisplay}\" TextTrimming=\"CharacterEllipsis\"", StringComparison.Ordinal)
        && !taskLayout.Contains("Text=\"在线 Extender\"", StringComparison.Ordinal),
        "Gateway、Extender 与 Node 应使用宽度稳定的手动刷新入口；Extender 遥测信息应分字段完整显示。Gateway 查询时隐藏 Extender 选择控件。");
    Assert(viewModel.Contains("public bool CanRefreshDiscovery => SupportsModernOta && IsMqttConnected && !IsDiscoveringDevices && !IsUpgradeInProgress;", StringComparison.Ordinal)
        && viewModel.Contains("OnPropertyChanged(nameof(CanRefreshDiscovery));", StringComparison.Ordinal)
        && viewModel.Contains("升级过程中不能刷新 Extender。", StringComparison.Ordinal)
        && viewModel.Contains("升级过程中不能刷新 Node。", StringComparison.Ordinal)
        && viewModel.Contains("if (!SupportsModernOta || IsDiscoveringDevices)", StringComparison.Ordinal)
        && !viewModel.Contains("SelectedTaskType != NodeTaskType || IsDiscoveringDevices", StringComparison.Ordinal),
        "设备刷新应只依赖 EcoLink、MQTT 连接和无活动升级；Node 查询不得依赖 Patch 或升级类型。");
    Assert(taskLayout.Contains("Margin=\"0,8,0,0\" Text=\"{Binding GatewayIdTaskHint}\"", StringComparison.Ordinal)
        && taskLayout.Contains("<Border Margin=\"0,10,0,0\" Padding=\"10\"", StringComparison.Ordinal),
        "反向 Patch 下方留白应保持紧凑。");
    var nodeDiscoveryStart = taskLayout.IndexOf("Visibility=\"{Binding NodeDiscoveryVisibility}\"", StringComparison.Ordinal);
    Assert(nodeDiscoveryStart >= 0
        && taskLayout.IndexOf("Text=\"批量选择 Node 类型\"", nodeDiscoveryStart, StringComparison.Ordinal) > nodeDiscoveryStart
        && taskLayout.IndexOf("Text=\"筛选 Node ID\"", nodeDiscoveryStart, StringComparison.Ordinal) > nodeDiscoveryStart
        && !taskLayout.Contains("Text=\"Node ID 筛选（可选）\"", StringComparison.Ordinal),
        "Node 类型批量选择和 Node ID 筛选应位于 Node 列表工具栏中。");
    Assert(!taskLayout.Contains("Content=\"{Binding NodeSelectionToggleText}\" Command=\"{Binding ToggleNodeSelectionCommand}\"", StringComparison.Ordinal)
        && taskLayout.Contains("Text=\"{Binding NodeDiscoveryStatus}\"", StringComparison.Ordinal)
        && taskLayout.Contains("VirtualizingPanel.VirtualizationMode=\"Recycling\"", StringComparison.Ordinal),
        "Node 应按类型自动选择，并使用虚拟化列表支持 256 个节点。");
    Assert(taskLayout.Contains("<Trigger Property=\"HasItems\" Value=\"False\">", StringComparison.Ordinal)
        && taskLayout.Contains("Text=\"无满足筛选条件的 Node\"", StringComparison.Ordinal)
        && taskLayout.Contains("MinHeight=\"54\"", StringComparison.Ordinal),
        "Node 筛选无结果时应保持稳定的列表高度并显示明确空状态。");
    Assert(taskLayout.Contains("Text=\"{Binding SequenceDisplay, Mode=OneWay}\"", StringComparison.Ordinal)
        && taskLayout.Contains("Text=\"{Binding NodeCountSummary, Mode=OneWay}\"", StringComparison.Ordinal)
        && taskLayout.Contains("Text=\"{Binding ExtenderCountSummary}\"", StringComparison.Ordinal)
        && viewModel.Contains("public string ExtenderCountSummary", StringComparison.Ordinal)
        && viewModel.Contains("private void RefreshExtenderSequenceNumbers()", StringComparison.Ordinal)
        && taskLayout.Contains("Text=\"{Binding OnlineStatusText, Mode=OneWay}\"", StringComparison.Ordinal)
        && taskLayout.Contains("MaxHeight=\"250\"", StringComparison.Ordinal)
        && viewModel.Contains("public string SequenceDisplay", StringComparison.Ordinal)
        && viewModel.Contains("public string NodeCountSummary", StringComparison.Ordinal)
        && viewModel.Contains("public bool IsOnline => Rssi < 0;", StringComparison.Ordinal)
        && viewModel.Contains("CanSelect = IsOnline &&", StringComparison.Ordinal)
        && viewModel.Contains("OrderByDescending(node => node.IsOnline)", StringComparison.Ordinal)
        && viewModel.Contains("OnPropertyChanged(nameof(NodeCountSummary));", StringComparison.Ordinal),
        "Extender 列表应显示序号和总数；Node 长列表应保持内部滚动，显示稳定序号和在线状态，并按在线、离线分组排序；离线 Node 不得选中。");
    Assert(taskLayout.Contains("x:Name=\"TaskConfigurationScrollViewer\"", StringComparison.Ordinal)
        && taskLayout.Contains("PreviewMouseWheel=\"OnNodeListPreviewMouseWheel\"", StringComparison.Ordinal)
        && codeBehind.Contains("nodeListScrollViewer.ScrollableHeight > 0", StringComparison.Ordinal)
        && codeBehind.Contains("TaskConfigurationScrollViewer.ScrollToVerticalOffset(", StringComparison.Ordinal),
        "Node 列表无法继续内部滚动时，鼠标滚轮应继续驱动升级配置页面滚动。");
    Assert(viewModel.Contains("public bool IsRefreshingExtenders", StringComparison.Ordinal)
        && viewModel.Contains("public bool IsRefreshingNodes", StringComparison.Ordinal)
        && viewModel.Contains("SelectEligibleNodesAfterRefresh();", StringComparison.Ordinal),
        "Extender/Node 刷新状态必须相互独立，Node 刷新后应自动选择当前类型的节点。");
    Assert(viewModel.Contains("group.SetFilter(NodeIdSearch);", StringComparison.Ordinal)
        && !viewModel.Contains("query = query.Where(node => node.NodeType == filterType.Value);", StringComparison.Ordinal)
        && viewModel.Contains("node.ApplyEligibility(null, null);", StringComparison.Ordinal)
        && !viewModel.Contains("group.SetFilter(NodeIdSearch, filterType, requiredPatchType", StringComparison.Ordinal),
        "Node 类型控件只能批量勾选匹配类型，不得隐藏其他类型；列表仅按 Node ID 搜索过滤，且不得被 Patch 类型或版本禁用。");
    Assert(viewModel.Contains("ClearDiscoveredExtenderResults();", StringComparison.Ordinal)
        && viewModel.Contains("ClearDiscoveredNodeResults();", StringComparison.Ordinal)
        && viewModel.Contains("results.Where(result => result.IsSuccess)", StringComparison.Ordinal),
        "设备刷新开始时应清理旧结果，失败结果不得继续显示为有效 Extender 或 Node。");
    var mqttNavigation = viewModel.IndexOf("AddNavigation(\"01\", \"MQTT 配置\")", StringComparison.Ordinal);
    var patchNavigation = viewModel.IndexOf("AddNavigation(\"02\", \"PATCH 中心\")", StringComparison.Ordinal);
    var taskNavigation = viewModel.IndexOf("AddNavigation(\"03\", \"升级任务\")", StringComparison.Ordinal);
    var reportNavigation = viewModel.IndexOf("AddNavigation(\"04\", \"历史报告\")", StringComparison.Ordinal);
    var logNavigation = viewModel.IndexOf("AddNavigation(\"05\", \"日志分析\")", StringComparison.Ordinal);
    var settingsNavigation = viewModel.IndexOf("AddNavigation(SupportsModernOta ? \"06\" : \"05\", \"系统设置\")", StringComparison.Ordinal);
    Assert(mqttNavigation >= 0
        && mqttNavigation < patchNavigation
        && patchNavigation < taskNavigation
        && taskNavigation < reportNavigation
        && reportNavigation < logNavigation
        && logNavigation < settingsNavigation
        && viewModel.Contains("item.Name == \"MQTT 配置\"", StringComparison.Ordinal),
        "EcoLink 导航顺序应为 MQTT、PATCH、升级任务、历史报告、日志分析、系统设置。");
    Assert(viewModel.Contains("Dictionary<string, ModeWorkspaceSettings> _modeWorkspaces", StringComparison.Ordinal)
        && viewModel.Contains("SaveCurrentModeUiState();", StringComparison.Ordinal)
        && viewModel.Contains("ApplyCurrentModeWorkspace();", StringComparison.Ordinal)
        && viewModel.Contains("RestoreCurrentModeUpgradeUiState();", StringComparison.Ordinal)
        && viewModel.Contains("report.Task.Mode == mode", StringComparison.Ordinal)
        && viewModel.Contains("report.Plan.Mode == mode", StringComparison.Ordinal)
        && viewModel.Contains("OtaTool/{CurrentModeKey}/{suffix}", StringComparison.Ordinal),
        "两种协议模式必须使用独立工作区、运行状态、报告视图和 Credential Manager 凭据键。");
    Assert(viewModel.Contains("autoExport: IsTerminalState(update.State) && !_isCycleUpgradeRunning", StringComparison.Ordinal)
        && viewModel.Contains("OtaTaskState.PartiallySucceeded => (Title: \"测试部分成功\"", StringComparison.Ordinal)
        && viewModel.Contains("报告已导出到", StringComparison.Ordinal)
        && xaml.Contains("Visibility=\"{Binding DialogResultStampVisibility}\"", StringComparison.Ordinal)
        && xaml.Contains("<RotateTransform Angle=\"-12\" />", StringComparison.Ordinal)
        && !viewModel.Contains("ExportActiveReportAsync", StringComparison.Ordinal),
        "成功或失败终态应自动导出报告、提示完整路径，并显示倾斜的通过/失败印章。");
    Assert(viewModel.Contains("PatchDialogAction.StartCycleUpgrade", StringComparison.Ordinal)
        && viewModel.Contains("BuildCycleUpgradeConfirmationMessage(forward, reverse, cycleInterval, CycleRounds)", StringComparison.Ordinal)
        && viewModel.Contains("循环轮数：{rounds} 轮（共 {rounds * 2} 次单次升级）", StringComparison.Ordinal)
        && viewModel.Contains("单次间隔：{intervalText}", StringComparison.Ordinal)
        && viewModel.Contains("正向 Patch：{Path.GetFileName(forward.PatchPath)}", StringComparison.Ordinal)
        && viewModel.Contains("反向 Patch：{Path.GetFileName(reverse.PatchPath)}", StringComparison.Ordinal),
        "循环升级启动前应使用统一弹框确认轮数、间隔和正反向 Patch。 ");
    Assert(viewModel.Contains("\"TRANSFER\" => \"分片传输\"", StringComparison.Ordinal),
        "TRANSFER 阶段应显示为分片传输。");
    Assert(viewModel.Contains("\"TRANSFER\" => \"数据传输\"", StringComparison.Ordinal)
        && viewModel.Contains("\"REPAIR\" => \"Node 下游升级\"", StringComparison.Ordinal)
        && viewModel.Contains("\"REPAIR\" when deviceType == DeviceType.Async => \"异步拓展器升级\"", StringComparison.Ordinal)
        && viewModel.Contains("\"REPAIR\" when deviceType == DeviceType.Sync => \"同步端升级\"", StringComparison.Ordinal)
        && viewModel.Contains("\"REQUEST_ACCEPTED\" => \"MQTT to 网关\"", StringComparison.Ordinal)
        && viewModel.Contains("\"PATCH_DOWNLOAD\" => \"HTTP to 网关\"", StringComparison.Ordinal)
        && viewModel.Contains("\"REPAIR\" when deviceType == DeviceType.Async => \"Sync to Async\"", StringComparison.Ordinal)
        && viewModel.Contains("\"REPAIR\" => \"Async to Node\"", StringComparison.Ordinal)
        && viewModel.Contains("deviceType == DeviceType.Node &&", StringComparison.Ordinal)
        && viewModel.Contains("OtaStagePresentation.Name(stage.Stage, report.Task.DeviceType, status.UsesCachedPackage)", StringComparison.Ordinal)
        && viewModel.Contains("Node 准备超时（{subtask.PreparedCount}/{subtask.TargetCount}）", StringComparison.Ordinal)
        && viewModel.Contains("public string DisplayReason => OtaStatusDisplay.Reason(Reason);", StringComparison.Ordinal)
        && viewModel.Contains("public static string Stage(string code) => StageDescription(code);", StringComparison.Ordinal)
        && viewModel.Contains("public static string State(string code) => StateDescription(code);", StringComparison.Ordinal),
        "阶段和状态应仅显示中文名称，传输方向统一使用 to，并准确提示 Node 准备超时进度。");
    Assert(viewModel.Contains("\"TRANSFER\" when usesCachedPackage => \"缓存复用\"", StringComparison.Ordinal)
        && viewModel.Contains("\"TRANSFER\" when usesCachedPackage => \"Sync 本地缓存\"", StringComparison.Ordinal)
        && viewModel.Contains("\"SKIPPED\" => \"已跳过\"", StringComparison.Ordinal)
        && viewModel.Contains("\"CACHE_REUSED\" => \"已复用缓存，跳过 Gateway to Sync 数据传输\"", StringComparison.Ordinal)
        && viewModel.Contains("var usesCachedPackage = _gatewayStatusDeviceType != DeviceType.Gateway && status.UsesCachedPackage;", StringComparison.Ordinal)
        && viewModel.Contains("GatewayPackageSourceSummary = _gatewayStatusDeviceType == DeviceType.Gateway", StringComparison.Ordinal)
        && xaml.Contains("Text=\"{Binding GatewayPackageSourceSummary}\"", StringComparison.Ordinal),
        "缓存复用任务应明确显示包来源；Gateway 自身升级必须忽略固件残留的 Sync 缓存字段。");
    Assert(viewModel.Contains("var displayStage = status.Stage;", StringComparison.Ordinal)
        && viewModel.Contains("_gatewayTaskSequence != status.TaskSequence", StringComparison.Ordinal)
        && viewModel.Contains("_gatewayTaskStartedAt?.AddMilliseconds(stage.StartOffsetMs)", StringComparison.Ordinal)
        && viewModel.Contains("var hasTerminalGatewayFact = _lastGatewayStatus is not null", StringComparison.Ordinal)
        && viewModel.Contains("GatewayStageColor = StatusColor.For(stateCode);", StringComparison.Ordinal),
        "总体阶段应采用 Gateway 阶段，阶段开始时间必须基于稳定任务起点，终态不得覆盖具体失败阶段。");
    Assert(xaml.Contains("Content=\"查看详细报告\"", StringComparison.Ordinal)
        && xaml.Contains("Content=\"归档报告\"", StringComparison.Ordinal)
        && xaml.Contains("GroupName=\"ReportScopeTabs\" Style=\"{StaticResource ModeRadio}\"", StringComparison.Ordinal)
        && xaml.Contains("IsChecked=\"{Binding IsShowingActiveReports, Mode=OneWay}\"", StringComparison.Ordinal)
        && xaml.Contains("IsChecked=\"{Binding IsShowingArchivedReports, Mode=OneWay}\"", StringComparison.Ordinal)
        && viewModel.Contains("public bool IsShowingActiveReports => !_showArchivedReports;", StringComparison.Ordinal)
        && viewModel.Contains("public bool IsShowingArchivedReports => _showArchivedReports;", StringComparison.Ordinal)
        && xaml.Contains("Key=\"Delete\" Command=\"{Binding DeleteReportCommand}\"", StringComparison.Ordinal)
        && xaml.Contains("SelectionMode=\"Extended\" SelectionChanged=\"OnReportSelectionChanged\"", StringComparison.Ordinal)
        && xaml.Contains("ItemsSource=\"{Binding ReportStatusFilters}\"", StringComparison.Ordinal)
        && xaml.Contains("ItemsSource=\"{Binding ReportTimeFilters}\"", StringComparison.Ordinal)
        && xaml.Contains("Command=\"{Binding ClearReportsCommand}\"", StringComparison.Ordinal)
        && xaml.Contains("Command=\"{Binding ClearReportFiltersCommand}\"", StringComparison.Ordinal)
        && codeBehind.Contains("viewModel.UpdateSelectedReports(listBox.SelectedItems.Cast<ReportListItem>());", StringComparison.Ordinal)
        && viewModel.Contains("private void ApplyReportFilters(Guid? preferredSelectionId = null)", StringComparison.Ordinal)
        && viewModel.Contains("filtered[index].SetSequenceNumber(index + 1);", StringComparison.Ordinal)
        && viewModel.Contains("private async Task DeleteReportsAsync(IReadOnlyList<ReportListItem> reports)", StringComparison.Ordinal)
        && xaml.Contains("Text=\"报告总结\"", StringComparison.Ordinal)
        && xaml.Contains("ItemsSource=\"{Binding SelectedReport.StageTimeline, Mode=OneWay}\"", StringComparison.Ordinal)
        && !xaml.Contains("Text=\"最近事件\"", StringComparison.Ordinal)
        && xaml.Contains("Visibility=\"{Binding GlobalDialogVisibility}\"", StringComparison.Ordinal),
        "历史报告应显示序号和去重后的阶段时间线，支持 Ctrl/Shift 多选、状态/时间筛选、批量归档删除和清空筛选结果，并使用应用内确认弹框。");
    Assert(xaml.Contains("Command=\"{Binding ConfirmPatchDialogCommand}\" IsDefault=\"{Binding IsGlobalDialogConfirmDefault}\"", StringComparison.Ordinal)
        && patchPage.Contains("Command=\"{Binding ConfirmPatchDialogCommand}\" IsDefault=\"{Binding IsPatchDialogConfirmDefault}\"", StringComparison.Ordinal)
        && viewModel.Contains("_patchDialogAction is PatchDialogAction.Delete or PatchDialogAction.Publish;", StringComparison.Ordinal)
        && viewModel.Contains("_patchDialogAction is not (PatchDialogAction.Delete or PatchDialogAction.Publish);", StringComparison.Ordinal),
        "所有应用内弹框都应支持按 Enter 确认，并且只能激活当前可见弹框的默认按钮。");
    Assert(!viewModel.Contains("MessageBox.Show", StringComparison.Ordinal)
        && !codeBehind.Contains("MessageBox.Show", StringComparison.Ordinal)
        && !appCodeBehind.Contains("MessageBox.Show", StringComparison.Ordinal)
        && appDialog.Contains("IsDefault=\"True\"", StringComparison.Ordinal)
        && appDialog.Contains("Background=\"#276EF1\"", StringComparison.Ordinal)
        && xaml.Contains("ItemsSource=\"{Binding GatewayIdHistory}\"", StringComparison.Ordinal)
        && xaml.Contains("IsEditable=\"True\"", StringComparison.Ordinal)
        && viewModel.Contains("await _mqtt.UnsubscribeAsync(previousTopic);", StringComparison.Ordinal)
        && viewModel.Contains("await ReplaceGatewaySubscriptionAsync(GatewaySubscriptionTopic);", StringComparison.Ordinal)
        && viewModel.Contains("MqttMessages.Clear();", StringComparison.Ordinal)
        && viewModel.Contains("if (existing is not null)", StringComparison.Ordinal)
        && !viewModel.Contains("GatewayIdHistory.Remove(existing);", StringComparison.Ordinal),
        "应用提示应使用统一样式；Gateway ID 历史选择不得被集合重排清空，切换主题时应取消旧订阅并清空收发记录。");
    Assert(appDialog.Contains("GlassFrameThickness=\"1\"", StringComparison.Ordinal)
        && !appDialog.Contains("AllowsTransparency=\"True\"", StringComparison.Ordinal)
        && !appDialog.Contains("DropShadowEffect", StringComparison.Ordinal)
        && appDialogCodeBehind.Contains("NativeWindowShadow.Apply(this);", StringComparison.Ordinal)
        && updateWindowCodeBehind.Contains("NativeWindowShadow.Apply(this);", StringComparison.Ordinal)
        && nativeWindowShadow.Contains("DwmSetWindowAttribute", StringComparison.Ordinal)
        && nativeWindowShadow.Contains("DwmncrpEnabled", StringComparison.Ordinal),
        "应用消息弹框和更新弹框应统一启用 Windows DWM 原生窗口阴影，不得继续使用透明软件阴影。 ");
    Assert(viewModel.Contains("return IsHttpServiceRunning ? GetLocalPatchUrl(patchPath) : GetPublicPatchUrl(patchPath);", StringComparison.Ordinal)
        && !viewModel.Contains("HttpUsesLocalServer && !_httpRangeServer.IsRunning", StringComparison.Ordinal)
        && viewModel.Contains("本地 HTTP Range 服务未运行，且未配置可用的公网 HTTP 地址", StringComparison.Ordinal),
        "Patch 下载地址应在本地服务运行时优先使用本地，否则自动回退公网地址。");
    var logPageStart = xaml.IndexOf("<!-- 日志分析 -->", StringComparison.Ordinal);
    var logPageEnd = xaml.IndexOf("<!-- 历史报告 -->", logPageStart, StringComparison.Ordinal);
    Assert(logPageStart >= 0 && logPageEnd > logPageStart, "未找到日志分析页面布局。 ");
    var logPageLayout = xaml[logPageStart..logPageEnd];
    Assert(logPageLayout.Contains("Text=\"{Binding LogAnalysisQualityScore}\"", StringComparison.Ordinal)
        && xaml.Contains("Text=\"{Binding LogAnalysisQualityGrade}\"", StringComparison.Ordinal)
        && xaml.Contains("ItemsSource=\"{Binding LogAnalysisResultLines, Mode=OneWay}\"", StringComparison.Ordinal)
        && xaml.Contains("Value=\"#C53333\"", StringComparison.Ordinal)
        && xaml.Contains("<Grid Visibility=\"{Binding LogPageVisibility}\">", StringComparison.Ordinal)
        && xaml.Contains("<Border Grid.Column=\"0\" Style=\"{StaticResource Card}\">", StringComparison.Ordinal)
        && xaml.Contains("<Border Grid.Row=\"2\" MinHeight=\"58\"", StringComparison.Ordinal)
        && xaml.Contains("<StackPanel Grid.Row=\"3\" Margin=\"0,10,0,0\">", StringComparison.Ordinal)
        && !logPageLayout.Contains("MaxHeight=\"270\"", StringComparison.Ordinal)
        && xaml.Contains("<ScrollViewer Grid.Column=\"2\" VerticalScrollBarVisibility=\"Auto\"", StringComparison.Ordinal)
        && !xaml.Contains("<ScrollViewer VerticalScrollBarVisibility=\"Auto\" HorizontalScrollBarVisibility=\"Disabled\">\n                                        <TextBlock Padding=\"18\"", StringComparison.Ordinal),
        "日志分析页应显示 100 分制质量评估、使用舒展排版，并仅在内容溢出时允许左右面板独立滚动。");
    Assert(xaml.Contains("ItemsSource=\"{Binding ImportedLogFiles}\"", StringComparison.Ordinal)
        && xaml.Contains("SelectionMode=\"Extended\"", StringComparison.Ordinal)
        && xaml.Contains("SelectionChanged=\"OnImportedLogSelectionChanged\"", StringComparison.Ordinal)
        && xaml.Contains("Text=\"{Binding SequenceDisplay, Mode=OneWay}\"", StringComparison.Ordinal)
        && xaml.Contains("Content=\"移出\" Command=\"{Binding DataContext.RemoveImportedLogFileCommand", StringComparison.Ordinal)
        && xaml.Contains("Content=\"移出所选\" Command=\"{Binding RemoveImportedLogFileCommand}\"", StringComparison.Ordinal)
        && xaml.Contains("Content=\"分析列表日志\"", StringComparison.Ordinal)
        && xaml.Contains("IsEnabled=\"{Binding HasImportedLogFiles}\"", StringComparison.Ordinal)
        && xaml.Contains("循环日志会按全部 SID 分轮解析", StringComparison.Ordinal)
        && codeBehind.Contains("viewModel.UpdateSelectedImportedLogFiles(listBox.SelectedItems.Cast<ImportedLogFileItem>());", StringComparison.Ordinal)
        && viewModel.Contains("public void UpdateSelectedImportedLogFiles(IEnumerable<ImportedLogFileItem> files)", StringComparison.Ordinal)
        && viewModel.Contains("_selectedImportedLogFiles.ToArray()", StringComparison.Ordinal)
        && viewModel.Contains("Directory.EnumerateFiles(LogDirectory, \"*.log\", SearchOption.TopDirectoryOnly)", StringComparison.Ordinal)
        && viewModel.Contains("File.Copy(item.FilePath, Path.Combine(analysisInputDirectory, item.FileName));", StringComparison.Ordinal)
        && viewModel.Contains("new LogAnalysisRequest(ActiveMode, LogAnalyzerExecutablePath, analysisInputDirectory, outputDirectory)", StringComparison.Ordinal),
        "日志目录导入后应显示带序号的清单，支持 Ctrl/Shift 多选和批量移出；分析器必须仅处理清单快照，并支持按全部 SID 解析循环日志。");
    Assert(viewModel.Contains("_lastLogBrowseDirectory = GetExistingBrowseDirectory(configuredLogDirectory)", StringComparison.Ordinal)
        && viewModel.Contains("? _lastLogBrowseDirectory", StringComparison.Ordinal)
        && viewModel.Contains("var initialDirectory = GetExistingBrowseDirectory(preferredBrowseDirectory);", StringComparison.Ordinal)
        && viewModel.Contains("_lastLogBrowseDirectory = LogDirectory;", StringComparison.Ordinal)
        && viewModel.Contains("!Directory.Exists(LogDirectory)", StringComparison.Ordinal)
        && viewModel.Contains("LogDirectory = string.Empty;", StringComparison.Ordinal)
        && viewModel.Contains("dialog.ShowDialog(owner)", StringComparison.Ordinal)
        && viewModel.Contains("current = Directory.GetParent(current)?.FullName;", StringComparison.Ordinal)
        && viewModel.Contains("无法打开日志目录选择器：", StringComparison.Ordinal),
        "日志目录失效时应先清除无效路径，目录选择器需绑定主窗口显示，并在异常时显示错误而不是导致界面崩溃。");
    Assert(viewModel.Contains("Rssi = node.Rssi > 0 ? -Math.Min(node.Rssi, 200) : Math.Max(node.Rssi, -200);", StringComparison.Ordinal),
        "Node RSSI 应统一规范为 dBm 负值后再显示和参与门限判断。");
    Assert(xaml.Contains("Content=\"清空\" Command=\"{Binding ClearGlobalLogCommand}\"", StringComparison.Ordinal)
        && xaml.Contains("仅保留本次运行最近 300 行", StringComparison.Ordinal)
        && xaml.Contains("x:Name=\"GlobalLogMinimizeButton\"", StringComparison.Ordinal)
        && xaml.Contains("Click=\"OnGlobalLogMinimizeClick\"", StringComparison.Ordinal)
        && codeBehind.Contains("_isGlobalLogMinimized = !_isGlobalLogMinimized;", StringComparison.Ordinal)
        && codeBehind.Contains("MinimizedGlobalLogHeight = 42", StringComparison.Ordinal)
        && codeBehind.Contains("GlobalLogTextBox.Visibility = _isGlobalLogMinimized ? Visibility.Collapsed : Visibility.Visible;", StringComparison.Ordinal)
        && viewModel.Contains("ClearGlobalLogCommand = new RelayCommand(_ => GlobalLogText = string.Empty);", StringComparison.Ordinal),
        "全局日志应明确仅为运行时缓存，并提供紧凑的清空和最小化入口。");
    Assert(viewModel.Contains("if (!SetProperty(ref _patchNameSuffix, value)) return;", StringComparison.Ordinal)
        && viewModel.Contains("UpdateGeneratedPatchNames();", StringComparison.Ordinal)
        && viewModel.Contains("PatchNameSuffix = workspace.PatchNameSuffix", StringComparison.Ordinal),
        "Patch 用户后缀修改后应立即更新正反向名称并自动持久化。");
    Assert(viewModel.Contains("public DeviceType? OtaDeviceType { get; }", StringComparison.Ordinal)
        && viewModel.Contains("item.OtaDeviceType == selectedDeviceType", StringComparison.Ordinal)
        && viewModel.Contains("ApplyManifestDetails(manifest, updateTaskType: false);", StringComparison.Ordinal)
        && viewModel.Contains("当前没有适用于“{SelectedTaskType}”的 Patch", StringComparison.Ordinal),
        "升级类型应保留用户选择，只展示设备类型匹配的 Patch，并在没有匹配项时明确提示。");
    Assert(viewModel.Contains("MatchesPatchDirection(previousForwardPatch, reverse: false)", StringComparison.Ordinal)
        && viewModel.Contains("MatchesPatchDirection(item, reverse: true)", StringComparison.Ordinal)
        && viewModel.Contains("public byte? OldVersion { get; }", StringComparison.Ordinal)
        && viewModel.Contains("public byte? NewVersion { get; }", StringComparison.Ordinal),
        "正向和反向 Patch 的默认选择必须按照 Manifest 版本方向匹配，不能依赖文件名或集合顺序。");
    Assert(viewModel.Contains("var expectedType = OtaMessageCodec.GatewayAuthSyncDeviceType;", StringComparison.Ordinal)
        && !viewModel.Contains("deviceType == DeviceType.Sync ? (byte)2 : (byte)1", StringComparison.Ordinal)
        && viewModel.Contains("DiscoverExtenderStatusesAsync", StringComparison.Ordinal)
        && viewModel.Contains("所有 0x28 信息查询均超时", StringComparison.Ordinal)
        && viewModel.Contains("个状态查询失败，已保留", StringComparison.Ordinal)
        && viewModel.Contains("item.GetSoftwareVersion(deviceType) != manifest.OldVersion", StringComparison.Ordinal)
        && viewModel.Contains("task.DeviceType is DeviceType.Sync or DeviceType.Async", StringComparison.Ordinal),
        "同步和异步升级必须使用 Gateway 鉴权类型 2 的承载板，并分别校验各自 MCU 的版本。");
    Assert(viewModel.Contains("SelectedTaskType == GatewayTaskType", StringComparison.Ordinal)
        && viewModel.Contains("QueryGatewayBasicInfoAsync(gatewayId.ToString())", StringComparison.Ordinal)
        && viewModel.Contains("ValidateGatewayVersionBeforeUpgrade(task)", StringComparison.Ordinal)
        && viewModel.Contains("请先点击“刷新 Gateway”查询当前软件版本。", StringComparison.Ordinal)
        && viewModel.Contains("ApplyGatewayImagePairVersions", StringComparison.Ordinal)
        && viewModel.Contains("当前 Gateway 可加入反向任务", StringComparison.Ordinal)
        && viewModel.Contains("patchNewVersion = identity.Version.Value;", StringComparison.Ordinal)
        && viewModel.Contains("完整镜像 {patch.FileName} 的目标版本为", StringComparison.Ordinal)
        && viewModel.Contains("ValidateCurrentTargetsForPlanItem", StringComparison.Ordinal)
        && viewModel.Contains("OtaTestPlanVersionProjection.FindPreviousCompatible", StringComparison.Ordinal)
        && viewModel.Contains("_wholePlanProjectedTargets", StringComparison.Ordinal)
        && viewModel.Contains("projectedState.Targets", StringComparison.Ordinal)
        && viewModel.Contains("Patch {patch.FileName} 缺少或未通过 .json 元数据校验", StringComparison.Ordinal)
        && !viewModel.Contains("ValidateGatewayVersionBeforeUpgradeAsync", StringComparison.Ordinal),
        "Gateway 应手动刷新当前版本；完整镜像选择必须自动刷新目标版本，串行队列应按前序任务推演版本，并校验元数据。");
}

static void VerifyFunctionalPanelLayout()
{
    var assetDirectory = Path.Combine(AppContext.BaseDirectory, "TestAssets");
    var appXaml = File.ReadAllText(Path.Combine(assetDirectory, "App.xaml"));
    var mainWindow = File.ReadAllText(Path.Combine(assetDirectory, "MainWindow.xaml"));
    var patchPage = File.ReadAllText(Path.Combine(assetDirectory, "PatchPage.xaml"));

    Assert(
        appXaml.Contains("<Style x:Key=\"FunctionalPanel\" TargetType=\"Border\">", StringComparison.Ordinal)
        && appXaml.Contains("<Setter Property=\"Background\" Value=\"#F5F8FC\" />", StringComparison.Ordinal)
        && appXaml.Contains("<Setter Property=\"CornerRadius\" Value=\"6\" />", StringComparison.Ordinal)
        && appXaml.Contains("<Setter Property=\"Padding\" Value=\"12\" />", StringComparison.Ordinal)
        && appXaml.Contains("<Style x:Key=\"FunctionalPanelTitle\" TargetType=\"TextBlock\">", StringComparison.Ordinal)
        && appXaml.Contains("<Setter Property=\"FontSize\" Value=\"16\" />", StringComparison.Ordinal),
        "独立功能区必须复用统一的浅蓝底、细边框、圆角、内边距和标题字号规则。");
    Assert(
        mainWindow.Contains("x:Name=\"PublicMqttBrokerPanel\"", StringComparison.Ordinal)
        && mainWindow.Contains("x:Name=\"LocalMqttBrokerPanel\"", StringComparison.Ordinal)
        && mainWindow.Contains("x:Name=\"MqttTopicPanel\"", StringComparison.Ordinal)
        && mainWindow.Contains("x:Name=\"UpgradeTaskConfigurationPanel\"", StringComparison.Ordinal)
        && mainWindow.Contains("x:Name=\"CycleUpgradeSettingsPanel\" Margin=\"0,18,0,0\" Style=\"{StaticResource FunctionalPanel}\"", StringComparison.Ordinal)
        && mainWindow.Contains("x:Name=\"UpgradeTaskQueuePanel\"", StringComparison.Ordinal)
        && System.Text.RegularExpressions.Regex.Matches(mainWindow, "Style=\"\\{StaticResource FunctionalPanel\\}\"").Count >= 6
        && System.Text.RegularExpressions.Regex.Matches(mainWindow, "Style=\"\\{StaticResource FunctionalPanelTitle\\}\"").Count >= 6,
        "MQTT 与升级页面的一级功能区必须使用统一功能区样式。");
    Assert(
        patchPage.Contains("x:Name=\"PatchBuildPanel\"", StringComparison.Ordinal)
        && patchPage.Contains("x:Name=\"PatchCatalogPanel\"", StringComparison.Ordinal)
        && patchPage.Contains("x:Name=\"LocalPatchPublishPanel\"", StringComparison.Ordinal)
        && patchPage.Contains("x:Name=\"PublicPatchPublishPanel\"", StringComparison.Ordinal)
        && System.Text.RegularExpressions.Regex.Matches(patchPage, "Style=\"\\{StaticResource FunctionalPanel\\}\"").Count >= 4
        && System.Text.RegularExpressions.Regex.Matches(patchPage, "Style=\"\\{StaticResource FunctionalPanelTitle\\}\"").Count >= 4,
        "Patch 制作、详情和发布功能区必须使用统一功能区样式。");
}

static void VerifyUpdateWindowBindings()
{
    var xaml = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestAssets", "UpdateWindow.xaml"));
    Assert(xaml.Contains("Value=\"{Binding ProgressPercent, Mode=OneWay}\"", StringComparison.Ordinal)
        && !xaml.Contains("Value=\"{Binding ProgressPercent}\"", StringComparison.Ordinal),
        "更新窗口的只读进度属性必须使用 OneWay 绑定，避免打开更新界面时触发 TwoWay 写入异常。");
}

static void VerifyUpgradeQualityAssessment()
{
    using var document = JsonDocument.Parse("""
        {
          "conclusions": {
            "device_upgrade_success": true,
            "parent_task_success": true,
            "overall_success": true
          },
          "counts": {
            "target": 5,
            "ready": 5,
            "boot_report": 5,
            "node_finished": 5,
            "aggregated_finished": 5
          },
          "maintenance": {
            "completed_count": 55,
            "latency_ms": { "p95": 705 }
          },
          "retries": { "maintenance_repeat": 47 },
          "sync_frame_timing": {
            "tx_failure_events": 1,
            "inferred_missed_frames": 14
          },
          "node_link_summary": { "weak_link_node_ids": ["0x03D5"] }
        }
        """);
    var assessment = OtaUpgradeQualityEvaluator.Evaluate(document.RootElement);
    Assert(assessment.Score == 86 && assessment.Grade == "良好",
        "升级质量评分未按闭环、完成度、可靠性和时延规则计算。");
    Assert(assessment.Details.Contains("闭环完整性  50/50", StringComparison.Ordinal)
        && assessment.Details.Contains("传输可靠性  9/20", StringComparison.Ordinal),
        "升级质量评估缺少可解释的评分明细。");

    using var cycleDocument = JsonDocument.Parse("""
        {
          "cycle": {
            "session_count": 2,
            "successful_session_count": 1
          },
          "sessions": [
            { "conclusions": { "device_upgrade_success": true, "parent_task_success": true } },
            { "conclusions": { "device_upgrade_success": false, "parent_task_success": false } }
          ],
          "conclusions": {
            "device_upgrade_success": false,
            "parent_task_success": false,
            "overall_success": false
          },
          "counts": {
            "target": 4,
            "ready": 3,
            "boot_report": 3,
            "node_finished": 3,
            "aggregated_finished": 3
          },
          "maintenance": {
            "completed_count": 2,
            "latency_ms": { "p95": 800 }
          },
          "retries": { "maintenance_repeat": 1 },
          "sync_frame_timing": {
            "tx_failure_events": 1,
            "inferred_missed_frames": 0
          },
          "node_link_summary": { "weak_link_node_ids": ["0x0002"] }
        }
        """);
    var cycleAssessment = OtaUpgradeQualityEvaluator.Evaluate(cycleDocument.RootElement);
    Assert(cycleAssessment.ClosedLoopScore == 26
        && cycleAssessment.Summary.Contains("2 次中有 1 次未闭环", StringComparison.Ordinal)
        && cycleAssessment.Details.Contains("循环日志共识别 2 次单次升级", StringComparison.Ordinal),
        "循环日志质量评估应按每个 SID 的闭环结果计分并显示轮次汇总。");
}

static void VerifyPatchCenterTitleCapitalization()
{
    var mainWindow = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestAssets", "MainWindow.xaml"));
    var patchPage = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestAssets", "PatchPage.xaml"));
    Assert(mainWindow.Contains("CommandParameter=\"PATCH 中心\"", StringComparison.Ordinal)
        && patchPage.Contains("Text=\"Patch 制作\"", StringComparison.Ordinal)
        && patchPage.Contains("Text=\"Patch 发布\"", StringComparison.Ordinal)
        && !patchPage.Contains("Text=\"PATCH ", StringComparison.Ordinal)
        && !patchPage.Contains("Content=\"PATCH ", StringComparison.Ordinal),
        "仅 PATCH 中心标题应全大写，页面内 Patch 文案应保留首字母大写。");
    Assert(System.Text.RegularExpressions.Regex.Matches(
            mainWindow,
            "<Grid.ColumnDefinitions><ColumnDefinition Width=\"\\*\" /><ColumnDefinition Width=\"16\" /><ColumnDefinition Width=\"\\*\" /></Grid.ColumnDefinitions>").Count >= 5
        && patchPage.Contains("<ColumnDefinition Width=\"16\" />", StringComparison.Ordinal)
        && System.Text.RegularExpressions.Regex.Matches(patchPage, "<ColumnDefinition Width=\"\\*\" />").Count >= 2,
        "所有双栏页面应使用相同的等宽列和 16 像素间距。");
}

static void VerifyMqttConfigurationTabs()
{
    var assetDirectory = Path.Combine(AppContext.BaseDirectory, "TestAssets");
    var mainWindow = File.ReadAllText(Path.Combine(assetDirectory, "MainWindow.xaml"));
    var mainViewModel = File.ReadAllText(Path.Combine(assetDirectory, "MainWindowViewModel.cs"));
    Assert(mainWindow.Contains("GroupName=\"MqttConfigurationTabs\"", StringComparison.Ordinal)
        && mainWindow.Contains("IsChecked=\"{Binding MqttClientUsesExternalBroker, Mode=OneWay}\"", StringComparison.Ordinal)
        && mainWindow.Contains("IsChecked=\"{Binding MqttClientUsesLocalBroker, Mode=OneWay}\"", StringComparison.Ordinal)
        && System.Text.RegularExpressions.Regex.Matches(mainWindow, "Command=\"{Binding SelectMqttConfigurationCommand}\"").Count == 2
        && mainWindow.Contains("Visibility=\"{Binding MqttExternalConfigurationVisibility}\"", StringComparison.Ordinal)
        && mainWindow.Contains("Visibility=\"{Binding MqttLocalConfigurationVisibility}\"", StringComparison.Ordinal)
        && mainWindow.Contains("<Grid MinHeight=\"440\">", StringComparison.Ordinal)
        && mainWindow.Contains("x:Name=\"MqttTopicPanel\" Grid.Row=\"1\" Margin=\"16,8,16,16\" Style=\"{StaticResource FunctionalPanel}\"", StringComparison.Ordinal)
        && !mainWindow.Contains("<TabItem Header=\"公网 MQTT 配置\">", StringComparison.Ordinal),
        "MQTT 本地/公网配置应使用统一的分段 Tab 样式。");
    Assert(mainViewModel.Contains("SelectMqttConfigurationCommand = new RelayCommand(SelectMqttConfiguration);", StringComparison.Ordinal)
        && mainViewModel.Contains("MqttClientUsesLocalBroker = string.Equals(selection, \"Local\", StringComparison.Ordinal);", StringComparison.Ordinal)
        && mainViewModel.Contains("public bool MqttClientUsesExternalBroker => !_mqttClientUsesLocalBroker;", StringComparison.Ordinal)
        && !mainViewModel.Contains("else if (!_mqttClientUsesLocalBroker)", StringComparison.Ordinal)
        && !mainViewModel.Contains("else if (!_httpUsesLocalServer)", StringComparison.Ordinal)
        && !mainViewModel.Contains("else if (!_isEcoLink)", StringComparison.Ordinal)
        && !mainViewModel.Contains("else if (!_isSpecifiedTarget)", StringComparison.Ordinal),
        "MQTT 分段 RadioButton 必须使用单向状态绑定和显式命令，避免启动时反向写入并覆盖持久化状态。");
    Assert(mainViewModel.Contains("private const string GatewayTaskType = \"网关升级\";", StringComparison.Ordinal)
        && mainViewModel.Contains("private const string SyncTaskType = \"拓展器-同步升级\";", StringComparison.Ordinal)
        && mainViewModel.Contains("private const string AsyncTaskType = \"拓展器-异步升级\";", StringComparison.Ordinal)
        && mainViewModel.Contains("private const string NodeTaskType = \"节点升级\";", StringComparison.Ordinal)
        && mainViewModel.Contains("NormalizeTaskType", StringComparison.Ordinal),
        "升级类型应显示统一中文名称，并兼容旧设置中的类型名称。");
}

static void VerifyNodeTypePresentation()
{
    var xaml = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestAssets", "MainWindow.xaml"));
    var viewModel = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestAssets", "MainWindowViewModel.cs"));
    Assert(xaml.Contains("ItemsSource=\"{Binding NodeTypeOptions}\"", StringComparison.Ordinal)
        && xaml.Contains("DisplayMemberPath=\"DisplayName\"", StringComparison.Ordinal)
        && xaml.Contains("SelectedItem=\"{Binding SelectedNodeTypeOption, Mode=TwoWay}\"", StringComparison.Ordinal)
        && xaml.Contains("Text=\"筛选 Node ID\"", StringComparison.Ordinal)
        && xaml.Contains("Text=\"{Binding NodeTypeDisplay, Mode=OneWay}\"", StringComparison.Ordinal)
        && xaml.Contains("Header=\"添加 Node 类型\"", StringComparison.Ordinal)
        && xaml.Contains("Command=\"{Binding AddNodeTypeCommand}\"", StringComparison.Ordinal)
        && !xaml.Contains("Node 类型（十进制", StringComparison.Ordinal),
        "Node 类型应支持添加名称（数字）选项，并在发现列表显示具体名称。");
    Assert(xaml.Contains("Text=\"批量选择 Node 类型\"", StringComparison.Ordinal)
        && viewModel.Contains("new(0, \"不选择\")", StringComparison.Ordinal)
        && viewModel.Contains("ClearNodeSelection();", StringComparison.Ordinal)
        && viewModel.Contains("node.IsSelected = node.NodeType == nodeType && node.CanSelect;", StringComparison.Ordinal),
        "Node 类型选择应批量标记同类型节点，并提供不选择项用于取消全部选择。");
    Assert(xaml.Contains("Text=\"失败处理策略\"", StringComparison.Ordinal)
        && xaml.Contains("ItemsSource=\"{Binding NodeRetryPolicies}\"", StringComparison.Ordinal)
        && xaml.Contains("SelectedValue=\"{Binding NodeRetryCount, Mode=TwoWay}\"", StringComparison.Ordinal)
        && viewModel.Contains("new(0, \"整批失败（基线）\")", StringComparison.Ordinal)
        && viewModel.Contains("new(1, \"失败隔离并重试一次\")", StringComparison.Ordinal),
        "Node 升级配置应提供默认整批失败和失败隔离重试一次两种策略。");
    Assert(xaml.Contains("Text=\"{Binding SoftwareVersionDisplay, Mode=OneWay}\"", StringComparison.Ordinal)
        && viewModel.Contains("ProtocolVersionFormatter.IsKnown(SoftwareVersion)", StringComparison.Ordinal)
        && viewModel.Contains("协议返回未知版本，不能升级", StringComparison.Ordinal)
        && viewModel.Contains("Math.Clamp(value, -200, 0)", StringComparison.Ordinal),
        "Node 原始版本 0/255 应显示为未知并禁止选择，RSSI 门限必须覆盖 -200～0 dBm。");
    Assert(viewModel.Contains("ValidateSelectedExtenderNodeCoverage", StringComparison.Ordinal)
        && viewModel.Contains("NodeTargetCoveragePolicy.Check", StringComparison.Ordinal)
        && viewModel.Contains(".Where(group => selectedExtenderIds.Contains(group.ExtenderId))", StringComparison.Ordinal),
        "Node 升级必须要求每个已勾选 Extender 都包含可升级目标，并清除未勾选 Extender 的残留目标。");
    var restoredNodeGroups = viewModel.IndexOf("foreach (var group in IsIpm ? [] : workspace.DiscoveredNodeGroups ?? [])", StringComparison.Ordinal);
    var restoredNodeTypeOptions = viewModel.IndexOf("RefreshNodeTypeOptions();", restoredNodeGroups, StringComparison.Ordinal);
    var restoredNodeEligibility = viewModel.IndexOf("RefreshNodeEligibility();", restoredNodeGroups, StringComparison.Ordinal);
    var restoredNodeSelection = viewModel.IndexOf("SelectNodesByType(_selectedNodeTypeValue);", restoredNodeEligibility, StringComparison.Ordinal);
    Assert(restoredNodeGroups >= 0
        && restoredNodeTypeOptions > restoredNodeGroups
        && restoredNodeEligibility > restoredNodeTypeOptions
        && restoredNodeSelection > restoredNodeEligibility,
        "恢复持久化 Node 列表后必须先重建类型筛选项、刷新节点资格，再恢复所选类型的勾选状态。");
}

static void VerifyGeneratedMetadataPresentation()
{
    var assetDirectory = Path.Combine(AppContext.BaseDirectory, "TestAssets");
    var mainWindow = File.ReadAllText(Path.Combine(assetDirectory, "MainWindow.xaml"));
    var patchPage = File.ReadAllText(Path.Combine(assetDirectory, "PatchPage.xaml"));

    Assert(patchPage.Contains("Text=\"{Binding ForwardPatchName, Mode=OneWay}\"", StringComparison.Ordinal)
        && patchPage.Contains("Text=\"{Binding ReversePatchName, Mode=OneWay}\"", StringComparison.Ordinal)
        && patchPage.Contains("Text=\"{Binding PatchNameSuffix, Mode=TwoWay, UpdateSourceTrigger=PropertyChanged}\"", StringComparison.Ordinal)
        && patchPage.Contains("MaxLength=\"16\"", StringComparison.Ordinal)
        && !patchPage.Contains("IsReadOnly=\"True\" Text=\"{Binding ForwardPatchName}", StringComparison.Ordinal)
        && !patchPage.Contains("IsReadOnly=\"True\" Text=\"{Binding ReversePatchName}", StringComparison.Ordinal),
        "Patch 名称应由最多 16 字节的用户后缀自动生成，并使用只读文本展示。");
    Assert(mainWindow.Contains("ToolTip=\"由所选 Patch 自动识别\"", StringComparison.Ordinal)
        && mainWindow.Contains("Text=\"{Binding OldVersionDisplay, Mode=OneWay}\"", StringComparison.Ordinal)
        && mainWindow.Contains("Text=\"{Binding NewVersionDisplay, Mode=OneWay}\"", StringComparison.Ordinal)
        && !mainWindow.Contains("ManualMcuVersionVisibility", StringComparison.Ordinal)
        && !mainWindow.Contains("IpmMcuUpgradeMode", StringComparison.Ordinal),
        "升级版本应只读展示，MCU 固定正式升级且不能手填版本。");
}

static async Task VerifyPatchAndTaskRulesAsync(string workspace)
{
    var patchPath = Path.Combine(workspace, "sample.patch");
    var bytes = Enumerable.Range(0, 64).Select(value => (byte)value).ToArray();
    await File.WriteAllBytesAsync(patchPath, bytes);

    var metadata = await PatchMetadata.FromFileAsync(patchPath);
    Assert(metadata.Length == bytes.Length, "差分包长度读取错误。");
    Assert(metadata.Md5.Length == 32 && metadata.Sha256.Length == 64, "差分包哈希读取错误。");
    Assert(PatchCapacityPolicy.Check(DeviceType.Node, 124 * 1024).IsAllowed, "Node 容量上限应允许。");
    Assert(!PatchCapacityPolicy.Check(DeviceType.Node, 124 * 1024 + 1).IsAllowed, "Node 超出容量上限应拒绝。");
    Assert(PatchCapacityPolicy.Check(DeviceType.Node, 112 * 1024, nodeType: 7).IsAllowed,
        "路灯控制器 Node Patch 应允许 112 KiB 边界。");
    Assert(!PatchCapacityPolicy.Check(DeviceType.Node, 112 * 1024 + 1, nodeType: 7).IsAllowed,
        "路灯控制器 Node Patch 超过 112 KiB 必须拒绝。");
    Assert(PatchCapacityPolicy.Check(DeviceType.Node, 124 * 1024, nodeType: 6).IsAllowed,
        "非路灯 Node Patch 应允许 124 KiB 边界。");
    Assert(PatchCapacityPolicy.Check(DeviceType.Sync, 0xD000).IsAllowed, "Sync 容量上限应为 52 KiB。");
    Assert(!PatchCapacityPolicy.Check(DeviceType.Sync, 0xD001).IsAllowed, "Sync 超出 52 KiB 应拒绝。");
    Assert(PatchCapacityPolicy.Check(DeviceType.Gateway, 0x200000).IsAllowed, "Gateway 容量上限应为 2 MiB。");
    Assert(!PatchCapacityPolicy.Check(DeviceType.Gateway, 0x200001).IsAllowed, "Gateway 超出 2 MiB 应拒绝。");

    var profile = new TraditionalProtocolProfile();
    var validTask = new OtaTask
    {
        Mode = OtaMode.Traditional,
        DeviceType = DeviceType.Gateway,
        Target = OtaTaskTarget.Specified("10010001"),
        OldVersion = "1",
        NewVersion = "2",
        PatchPath = patchPath,
    };
    Assert(OtaTaskValidator.Validate(validTask, profile).IsValid, "传统 Gateway 定向任务应合法。");

    var invalidTask = new OtaTask
    {
        Mode = validTask.Mode,
        DeviceType = DeviceType.Node,
        Target = validTask.Target,
        OldVersion = validTask.OldVersion,
        NewVersion = validTask.NewVersion,
        PatchPath = validTask.PatchPath,
    };
    Assert(!OtaTaskValidator.Validate(invalidTask, profile).IsValid, "传统模式必须拒绝 Node 任务。");

    OtaTask CreateEcoNodeTask(
        IReadOnlyList<OtaExtenderTarget> targets,
        string patchUrl = "http://127.0.0.1:8080/sample.patch",
        int nodeRetryCount = 0,
        int nodeType = 4,
        PatchCapacityLimits? capacityLimits = null) => new()
    {
        Mode = OtaMode.EcoLink,
        DeviceType = DeviceType.Node,
        GatewayId = "704027",
        Target = OtaTaskTarget.Specified(targets.SelectMany(target => target.NodeIds).ToArray()),
        ExtenderTargets = targets,
        NodeType = nodeType,
        NodeRetryCount = nodeRetryCount,
        OldVersion = "1",
        NewVersion = "2",
        PatchPath = patchPath,
        PatchUrl = patchUrl,
        PatchMd5 = metadata.Md5,
        CapacityLimits = capacityLimits,
    };

    var nodeTask = CreateEcoNodeTask([new OtaExtenderTarget("10010001", ["1", "2", "3"])]);
    Assert(OtaTaskValidator.Validate(nodeTask, new EcoLinkProtocolProfile()).IsValid, "EcoLink Node 任务应合法。");
    Assert(!OtaTaskValidator.Validate(CreateEcoNodeTask(
        [new OtaExtenderTarget("10010001", ["1"])], nodeType: 2), new EcoLinkProtocolProfile()).IsValid &&
           !OtaTaskValidator.Validate(CreateEcoNodeTask(
        [new OtaExtenderTarget("10010001", ["1"])], nodeType: 3), new EcoLinkProtocolProfile()).IsValid,
        "2.0 协议的 Extender 类型 2/3 不能作为 Node 类型。");
    Assert(!OtaTaskValidator.Validate(CreateEcoNodeTask(
        [new OtaExtenderTarget("10010001", ["1"])],
        capacityLimits: new PatchCapacityLimits(Node: 32)), new EcoLinkProtocolProfile()).IsValid,
        "任务执行校验必须使用当前工作区配置的 Node 门限。");
    var repeatedAcrossExtenders = CreateEcoNodeTask([
        new OtaExtenderTarget("10010001", ["1"]),
        new OtaExtenderTarget("10010002", ["1"]),
    ]);
    Assert(OtaTaskValidator.Validate(repeatedAcrossExtenders, new EcoLinkProtocolProfile()).IsValid,
        "相同 Node ID 位于不同 Extender 时应允许。");
    var repeatedWithinExtender = CreateEcoNodeTask([
        new OtaExtenderTarget("10010001", ["1", "1"]),
    ]);
    Assert(!OtaTaskValidator.Validate(repeatedWithinExtender, new EcoLinkProtocolProfile()).IsValid,
        "同一 Extender 内重复 Node ID 应拒绝。");
    var nodes256 = Enumerable.Range(1, 256).Select(value => value.ToString()).ToArray();
    var nodes257 = Enumerable.Range(1, 257).Select(value => value.ToString()).ToArray();
    Assert(OtaTaskValidator.Validate(
        CreateEcoNodeTask([new OtaExtenderTarget("10010001", nodes256)]),
        new EcoLinkProtocolProfile()).IsValid,
        "Node OTA 应允许 256 个目标。");
    Assert(!OtaTaskValidator.Validate(
        CreateEcoNodeTask([new OtaExtenderTarget("10010001", nodes257)]),
        new EcoLinkProtocolProfile()).IsValid,
        "Node OTA 应拒绝超过 256 个目标。");
    var nodeRequest = OtaMessageCodec.CreateUpgradeRequest(nodeTask, 2);
    Assert(nodeRequest.JsonPayload.Contains("\"node_type\":4", StringComparison.Ordinal)
        && nodeRequest.JsonPayload.Contains("\"node_retry_count\":0", StringComparison.Ordinal)
        && nodeRequest.JsonPayload.Contains("\"nodes\":[1,2,3]", StringComparison.Ordinal),
        "Node 任务编码必须携带数字型默认重试策略 0。");
    var retryNodeTask = CreateEcoNodeTask(
        [new OtaExtenderTarget("10010001", ["1"])],
        nodeRetryCount: 1);
    using (var retryRequestJson = JsonDocument.Parse(OtaMessageCodec.CreateUpgradeRequest(retryNodeTask, 4).JsonPayload))
    {
        Assert(retryRequestJson.RootElement.GetProperty("ota").GetProperty("node_retry_count").ValueKind == JsonValueKind.Number
            && retryRequestJson.RootElement.GetProperty("ota").GetProperty("node_retry_count").GetInt32() == 1,
            "Node 重试策略必须在 ota 内按 JSON 数字 1 下发。");
    }
    var invalidRetryTask = CreateEcoNodeTask(
        [new OtaExtenderTarget("10010001", ["1"])],
        nodeRetryCount: 2);
    Assert(!OtaTaskValidator.Validate(invalidRetryTask, new EcoLinkProtocolProfile()).IsValid,
        "Node 重试策略只能是 0 或 1。");
    const string timestampedPatchUrl = "http://127.0.0.1:8080/street-light-v1-to-v2-1788317157.patch";
    var timestampedRequest = OtaMessageCodec.CreateUpgradeRequest(
        CreateEcoNodeTask([new OtaExtenderTarget("10010001", ["1"])], timestampedPatchUrl),
        3);
    using (var requestJson = JsonDocument.Parse(timestampedRequest.JsonPayload))
    {
        var net = requestJson.RootElement.GetProperty("ota").GetProperty("net");
        var gatewayFileName = net.GetProperty("file").GetString() ?? string.Empty;
        Assert(net.GetProperty("addr").GetString() == timestampedPatchUrl,
            "带时间戳的 Patch URL 不应被改写。");
        Assert(gatewayFileName == "street-light-v1-to-v2-1788317157.patch"
            && Encoding.UTF8.GetByteCount(gatewayFileName) <= OtaMessageCodec.GatewayFileNameMaxUtf8Bytes,
            "Gateway 必须接收完整 Patch 文件名，且文件名应处于 64 字节缓存安全范围内。");
    }
    var oversizedPatchUrl = "http://127.0.0.1/" + new string('a', 240) + "/sample.patch";
    Assert(OtaMessageCodec.ValidateGatewayPatchUrl(oversizedPatchUrl)?.Contains("超过 Gateway 地址缓存上限", StringComparison.Ordinal) == true,
        "超过 Gateway 256 字节地址缓存的 Patch URL 必须在下发前被拒绝。");
    Assert(!OtaTaskValidator.Validate(
            CreateEcoNodeTask([new OtaExtenderTarget("10010001", ["1"])], oversizedPatchUrl),
            new EcoLinkProtocolProfile()).IsValid,
        "超过 Gateway 地址缓存的 Patch URL 必须在任务预检阶段被拒绝。");
    var oversizedPatchFileNameUrl = "http://127.0.0.1:8080/" + new string('a', 58) + ".patch";
    Assert(OtaMessageCodec.ValidateGatewayPatchUrl(oversizedPatchFileNameUrl)?.Contains("超过 Gateway 文件名缓存上限", StringComparison.Ordinal) == true,
        "超过 Gateway 64 字节文件名缓存的 Patch 文件名必须在下发前被拒绝。");
    Assert(OtaMessageCodec.ToProtocolDeviceType(DeviceType.Sync) == "iote" && OtaMessageCodec.ToProtocolDeviceType(DeviceType.Async) == "ex_mcu", "Gateway OTA 设备类型映射错误。");
}

static async Task VerifySettingsPersistenceAsync(string workspace)
{
    var settingsPath = Path.Combine(workspace, "settings.json");
    var store = new JsonSettingsStore(settingsPath);
    var savedPlan = CreateSmokeTestPlan(continueOnFailure: false, interItemDelaySeconds: 2);
    var expected = new AppSettings
    {
        MqttHost = "broker.example", MqttPort = 1884, HttpRootDirectory = workspace, HttpPort = 9080,
        MqttUseTls = true, MqttUserName = "tester", MqttClientUsesLocalBroker = false, LocalBrokerPort = 1885, LocalBrokerUserName = "local-user",
        HttpUsesLocalServer = false, PublicHttpBaseUrl = "https://files.example/ota/", SftpHost = "sftp.example", SftpPort = 2222,
        SftpPrivateKeyPath = "D:\\keys\\ota", LogDirectory = "D:\\logs",
        PatchNameSuffix = "jp01", ForwardPatchName = "socket-v1-to-v2-jp01.patch", ReversePatchName = "socket-v2-to-v1-jp01.patch",
        NodeRetryCount = 1,
        CycleIntervalMode = "随机间隔", CycleRandomMinimumSeconds = 3, CycleRandomMaximumSeconds = 9,
        GatewayIdHistory = ["704027", "704065"],
        CustomNodeTypes = [new NodeTypeDefinitionSettings(9, "烟感")],
        DiscoveredExtenders =
        [
            new DiscoveredExtenderSettings(
                1821385, "0x8000011c", 2, 1, true, 23, 0x1234, -200, -5, 4, 5),
        ],
        DiscoveredNodeGroups =
        [
            new DiscoveredNodeGroupSettings(
                1821385,
                [new DiscoveredNodeSettings(53936, 4, 1, -200, true)],
                string.Empty,
                2),
        ],
        ActiveMode = "Traditional",
        ModeWorkspaces = new Dictionary<string, ModeWorkspaceSettings>(StringComparer.OrdinalIgnoreCase)
        {
            ["EcoLink"] = new()
            {
                SelectedPageName = "升级任务",
                SelectedTaskType = "节点升级",
                MqttClientUsesLocalBroker = false,
                GatewayId = "eco-gateway",
                GatewayIdHistory = ["704027", "704065"],
                NodeType = 9,
                NodeRetryCount = 1,
                TestPlanTemplates = [savedPlan],
                SelectedTestPlanId = savedPlan.Id,
            },
            ["Traditional"] = new()
            {
                SelectedPageName = "PATCH 中心",
                SelectedTaskType = "拓展器-同步升级",
                GatewayId = "traditional-gateway",
                GatewayIdHistory = ["800001"],
            },
        },
    };
    await store.SaveAsync(expected);
    var actual = await store.LoadAsync();
    var synchronous = store.Load();
    Assert(actual.MqttHost == expected.MqttHost && actual.MqttPort == expected.MqttPort && actual.HttpPort == expected.HttpPort
        && actual.MqttUseTls && actual.MqttUserName == expected.MqttUserName && !actual.MqttClientUsesLocalBroker
        && actual.LocalBrokerPort == expected.LocalBrokerPort && actual.LocalBrokerUserName == expected.LocalBrokerUserName
        && !actual.HttpUsesLocalServer && actual.PublicHttpBaseUrl == expected.PublicHttpBaseUrl && actual.SftpPort == expected.SftpPort
        && actual.SftpPrivateKeyPath == expected.SftpPrivateKeyPath && actual.LogDirectory == expected.LogDirectory
        && actual.PatchNameSuffix == expected.PatchNameSuffix
        && actual.ForwardPatchName == expected.ForwardPatchName && actual.ReversePatchName == expected.ReversePatchName
        && actual.CycleIntervalMode == expected.CycleIntervalMode
        && actual.CycleRandomMinimumSeconds == expected.CycleRandomMinimumSeconds
        && actual.CycleRandomMaximumSeconds == expected.CycleRandomMaximumSeconds
        && actual.GatewayIdHistory.SequenceEqual(expected.GatewayIdHistory)
        && actual.CustomNodeTypes.Count == 1 && actual.CustomNodeTypes[0] == new NodeTypeDefinitionSettings(9, "烟感")
        && actual.DiscoveredExtenders.Count == 1 && actual.DiscoveredExtenders[0].ExtenderId == 1821385
        && actual.DiscoveredExtenders[0].IsSelected
        && actual.DiscoveredExtenders[0].AsyncSoftwareVersion == 23
        && actual.DiscoveredExtenders[0].AsyncAddress == 0x1234
        && actual.DiscoveredExtenders[0].SyncRssi == -200
        && actual.DiscoveredExtenders[0].SyncSnr == -5
        && actual.DiscoveredExtenders[0].OnlineCount == 4
        && actual.DiscoveredExtenders[0].TotalCount == 5
        && actual.DiscoveredNodeGroups.Count == 1 && actual.DiscoveredNodeGroups[0].Nodes.Count == 1
        && actual.DiscoveredNodeGroups[0].Nodes[0].NodeId == 53936
        && actual.DiscoveredNodeGroups[0].Nodes[0].NodeType == 4
        && actual.DiscoveredNodeGroups[0].Nodes[0].Rssi == -200
        && actual.DiscoveredNodeGroups[0].Nodes[0].IsSelected
        && actual.DiscoveredNodeGroups[0].ReportedCount == 2
        && actual.ActiveMode == "Traditional"
        && actual.ModeWorkspaces.Count == 2
        && actual.ModeWorkspaces["EcoLink"].SelectedPageName == "升级任务"
        && actual.ModeWorkspaces["EcoLink"].SelectedTaskType == "节点升级"
        && actual.ModeWorkspaces["EcoLink"].NodeType == 9
        && actual.ModeWorkspaces["EcoLink"].NodeRetryCount == 1
        && actual.ModeWorkspaces["EcoLink"].GatewayIdHistory.SequenceEqual(["704027", "704065"])
        && actual.ModeWorkspaces["EcoLink"].TestPlanTemplates.Single().Items.First().NodeRetryCount == 1
        && actual.ModeWorkspaces["EcoLink"].TestPlanTemplates.Single().Id == savedPlan.Id
        && actual.ModeWorkspaces["EcoLink"].SelectedTestPlanId == savedPlan.Id
        && actual.ModeWorkspaces["Traditional"].GatewayId == "traditional-gateway",
        "JSON 设置或设备发现结果持久化错误。");
    Assert(synchronous.ActiveMode == expected.ActiveMode
        && !synchronous.ModeWorkspaces["EcoLink"].MqttClientUsesLocalBroker,
        "启动窗口同步预载设置失败。");
    var migrated = ModeWorkspaceSettings.FromLegacy(expected);
    Assert(migrated.MqttHost == expected.MqttHost
        && migrated.SelectedTaskType == expected.SelectedTaskType
        && migrated.PatchNameSuffix == expected.PatchNameSuffix
        && migrated.NodeRetryCount == 1
        && migrated.GatewayIdHistory.SequenceEqual(expected.GatewayIdHistory)
        && migrated.CustomNodeTypes.Count == 1
        && migrated.DiscoveredNodeGroups.Count == 1,
        "旧版顶层设置迁移到模式工作区失败。");
    var legacySettingsPath = Path.Combine(workspace, "legacy-settings.json");
    await File.WriteAllTextAsync(
        legacySettingsPath,
        "{\"discoveredExtenders\":[{\"extenderId\":101,\"detail\":\"legacy\",\"deviceType\":2,\"softwareVersion\":1,\"isSelected\":true}],\"discoveredNodeGroups\":[{\"extenderId\":101,\"nodes\":[{\"nodeId\":1,\"nodeType\":5,\"softwareVersion\":1,\"rssi\":-58,\"isSelected\":true}],\"error\":\"\"}]}" );
    var legacySettings = await new JsonSettingsStore(legacySettingsPath).LoadAsync();
    Assert(legacySettings.DiscoveredExtenders.Single().AsyncAddress is null &&
           legacySettings.DiscoveredExtenders.Single().SyncRssi is null &&
           legacySettings.DiscoveredNodeGroups.Single().ReportedCount is null &&
           legacySettings.DiscoveredNodeGroups.Single().Nodes.Single().Rssi == -58 &&
           legacySettings.TestPlanTemplates.Count == 0 &&
           legacySettings.NodeRetryCount == 0 &&
           legacySettings.SelectedTestPlanId is null,
        "旧设置缺少新增状态字段时应使用默认值，无需迁移脚本。");
}

static async Task VerifyHttpRangeServerAsync(string workspace)
{
    var root = Path.Combine(workspace, "http-root");
    Directory.CreateDirectory(root);
    var payload = Enumerable.Range(0, 10).Select(value => (byte)value).ToArray();
    await File.WriteAllBytesAsync(Path.Combine(root, "firmware.bin"), payload);

    await using var server = new HttpRangeServer();
    var port = GetFreeTcpPort();
    await server.StartAsync(new HttpRangeServerOptions(root, port));
    using var client = new HttpClient { BaseAddress = server.BaseAddress };

    var fullResponse = await client.GetAsync("firmware.bin");
    Assert(fullResponse.StatusCode == HttpStatusCode.OK, "完整 GET 应返回 200。");
    Assert((await fullResponse.Content.ReadAsByteArrayAsync()).SequenceEqual(payload), "完整 GET 内容错误。");

    using var rangeRequest = new HttpRequestMessage(HttpMethod.Get, "firmware.bin");
    rangeRequest.Headers.Range = new RangeHeaderValue(2, 5);
    var rangeResponse = await client.SendAsync(rangeRequest);
    Assert(rangeResponse.StatusCode == HttpStatusCode.PartialContent, "Range GET 应返回 206。");
    Assert(rangeResponse.Content.Headers.ContentRange?.ToString() == "bytes 2-5/10", "Content-Range 错误。");
    Assert((await rangeResponse.Content.ReadAsByteArrayAsync()).SequenceEqual(payload[2..6]), "Range GET 内容错误。");

    using var headRequest = new HttpRequestMessage(HttpMethod.Head, "firmware.bin");
    var headResponse = await client.SendAsync(headRequest);
    Assert(headResponse.StatusCode == HttpStatusCode.OK && headResponse.Content.Headers.ContentLength == payload.Length, "HEAD 响应错误。");
    var md5 = (await PatchMetadata.FromFileAsync(Path.Combine(root, "firmware.bin"))).Md5;
    Assert((await HttpFileVerifier.VerifyAsync(new Uri(server.BaseAddress!, "firmware.bin"), payload.Length, md5, verifyFullMd5: true)).IsSuccess, "HTTP 文件完整性验证失败。");

    using var transientClient = new HttpClient(new TransientPatchHttpHandler(payload));
    var transientResult = await HttpFileVerifier.VerifyAsync(
        transientClient,
        new Uri("http://ota.test/firmware.bin"),
        payload.Length,
        md5,
        verifyFullMd5: true);
    Assert(transientResult.IsSuccess, "HTTP 文件校验应自动重试临时 503 响应。");
}

static async Task VerifyProtocolCodecAndRunnerAsync(string workspace)
{
    var patchPath = Path.Combine(workspace, "runner.patch");
    await File.WriteAllBytesAsync(patchPath, Enumerable.Repeat((byte)0x5A, 64).ToArray());
    var metadata = await PatchMetadata.FromFileAsync(patchPath);
    var task = new OtaTask
    {
        Mode = OtaMode.Traditional,
        DeviceType = DeviceType.Gateway,
        GatewayId = "704027",
        Target = OtaTaskTarget.Broadcast(),
        OldVersion = "1",
        NewVersion = "2",
        PatchPath = patchPath,
        PatchUrl = "http://127.0.0.1:8080/runner.patch",
        PatchMd5 = metadata.Md5,
    };
    var request = OtaMessageCodec.CreateUpgradeRequest(task, 1001);
    var cancelRequest = OtaMessageCodec.CreateCancelRequest(task, 1004);
    var basicInfoQuery = OtaMessageCodec.CreateGatewayBasicInfoQuery(task.GatewayId, 1002);
    Assert(basicInfoQuery.Topic == "ucchip/down/sgw/704027/1002", "Basic info query topic is invalid.");
    Assert(basicInfoQuery.JsonPayload.Contains("\"cmd\":3", StringComparison.Ordinal)
        && basicInfoQuery.JsonPayload.Contains("\"query\":\"base\"", StringComparison.Ordinal), "Basic info query payload is invalid.");
    Assert(request.Topic == "ucchip/down/sgw/704027/1001", "升级请求 Topic 错误。");
    Assert(request.JsonPayload.Contains("\"cmd\":5", StringComparison.Ordinal), "升级请求 cmd 错误。");
    Assert(cancelRequest.JsonPayload.Contains("\"cmd\":5", StringComparison.Ordinal)
        && cancelRequest.JsonPayload.Contains("\"active\":0", StringComparison.Ordinal),
        "取消请求应使用 cmd=5 active=0。");
    Assert(!request.JsonPayload.Contains("targets", StringComparison.Ordinal), "广播升级不得发送目标 ID。 ");
    var statusQuery = OtaMessageCodec.CreateStatusQuery(task.GatewayId, 1003, 1001, 0);
    Assert(statusQuery.JsonPayload.Contains("\"query_seq\":1003", StringComparison.Ordinal), "状态查询未携带 query_seq。");
    Assert(OtaMessageCodec.TryParseGatewayFinalResult("{\"cmd\":6,\"old_ver\":1,\"new_ver\":2,\"dev_type\":\"gateway\",\"prompt\":\"upgrade process has end!\"}", out var final) && final!.IsSuccess, "最终结果消息解析错误。");
    const string statusJson = "{\"cmd\":9,\"ota_status\":{\"query_seq\":2,\"task_seq\":1001,\"session_id\":4000000001,\"result\":\"OK\",\"status\":\"RUNNING\",\"stage\":\"TRANSFER\",\"task_elapsed_ms\":1234,\"package_source\":\"CACHE\",\"cache_target_total\":2,\"cache_hit_count\":2,\"cache_query_elapsed_ms\":86,\"stages\":[{\"stage\":\"TRANSFER\",\"state\":\"SKIPPED\",\"start_offset_ms\":100,\"duration_ms\":0,\"reason\":\"CACHE_REUSED\"}],\"subtasks\":[{\"extender_id\":704028,\"stage\":\"TRANSFER\",\"result\":\"RUNNING\",\"elapsed_ms\":1234,\"target_count\":2,\"prepared_count\":1,\"success_count\":1,\"failed_count\":0,\"reason\":\"\",\"cache_result\":\"HIT\"}]}}";
    Assert(OtaMessageCodec.TryParseGatewayStatus(statusJson, out var status)
        && status!.TaskSequence == 1001
        && status.SessionId == 4000000001U
        && status.TaskElapsedMs == 1234
        && status.UsesCachedPackage
        && status.PackageSource == "CACHE"
        && status.CacheTargetTotal == 2
        && status.CacheHitCount == 2
        && status.CacheQueryElapsedMs == 86
        && status.Stages.Count == 1
        && status.Subtasks.Count == 1
        && status.Subtasks[0].PreparedCount == 1
        && status.Subtasks[0].CacheResult == "HIT", "缓存来源、阶段、准备计数或子任务解析错误。");
    const string legacyStatusJson = "{\"cmd\":9,\"ota_status\":{\"query_seq\":3,\"task_seq\":1001,\"result\":\"OK\",\"status\":\"RUNNING\",\"stage\":\"TRANSFER\",\"stages\":[]}}";
    Assert(OtaMessageCodec.TryParseGatewayStatus(legacyStatusJson, out var legacyStatus)
        && legacyStatus is not null
        && !legacyStatus.UsesCachedPackage
        && string.IsNullOrEmpty(legacyStatus.PackageSource)
        && legacyStatus.CacheTargetTotal is null,
        "旧 Gateway 未提供缓存字段时应保持兼容并沿用完整传输显示。");
    const string compatibleCacheStatusJson = "{\"cmd\":9,\"ota_status\":{\"query_seq\":4,\"task_seq\":1001,\"result\":\"OK\",\"status\":\"RUNNING\",\"stage\":\"REPAIR\",\"stages\":[{\"stage\":\"TRANSFER\",\"state\":\"PASSED\",\"reason\":\"CACHE_REUSED\"}]}}";
    Assert(OtaMessageCodec.TryParseGatewayStatus(compatibleCacheStatusJson, out var compatibleCacheStatus)
        && compatibleCacheStatus?.UsesCachedPackage == true,
        "Gateway 暂未增加 SKIPPED 状态时，工具应能通过 CACHE_REUSED 原因识别缓存复用。");
    const string partialSuccessStatusJson = "{\"cmd\":9,\"ota_status\":{\"query_seq\":5,\"task_seq\":1001,\"session_id\":12,\"result\":\"OK\",\"status\":\"PARTIAL_SUCCESS\",\"stage\":\"FINISHED\",\"node_retry_count\":1,\"retry_round\":1,\"target_total\":5,\"target_success\":4,\"target_failed\":1,\"failed_node_list\":[{\"extender_id\":51890,\"node_type\":5,\"node_id\":64385},{\"extender_id\":51890,\"node_type\":6,\"node_id\":64385}]}}";
    Assert(OtaMessageCodec.TryParseGatewayStatus(partialSuccessStatusJson, out var partialStatus)
        && partialStatus?.NodeRetryCount == 1
        && partialStatus.RetryRound == 1
        && partialStatus.TargetSuccess == 4
        && partialStatus.TargetFailed == 1
        && partialStatus.FailedNodes.Count == 2,
        "部分成功状态必须解析重试回显、统计和按 Extender/类型/Node 三元组保留失败名单。");
    const string acceptedAckJson = "[{\"cmd\":10,\"ver\":\"v2.0\",\"ota_ack\":{\"task_seq\":1001,\"session_id\":123456789,\"accepted\":1,\"duplicate\":0,\"result\":\"ACCEPTED\",\"status\":\"RUNNING\",\"reason\":\"\"}}]";
    Assert(OtaMessageCodec.TryParseGatewayOtaRequestAck(acceptedAckJson, out var acceptedAck)
        && acceptedAck is { TaskSequence: 1001, SessionId: 123456789, Accepted: true, Duplicate: false }
        && acceptedAck.Result == "ACCEPTED",
        "cmd=10 业务受理应答应兼容 MQTT 外层数组并解析任务序号、SID 和受理结果。");
    Assert(!OtaMessageCodec.TryParseGatewayOtaRequestAck(
            "{\"cmd\":10,\"ota_ack\":{\"task_seq\":1001,\"session_id\":1,\"accepted\":2,\"duplicate\":0,\"result\":\"ACCEPTED\",\"status\":\"RUNNING\",\"reason\":\"\"}}",
            out _),
        "非法 accepted 值不得作为有效业务受理应答。 ");

    await using var fakeMqtt = new FakeMqttTransport();
    await using var runner = new OtaTaskRunner(fakeMqtt, new TraditionalProtocolProfile(), new InMemoryTaskSequenceStore());
    OtaExecutionUpdate? completion = null;
    runner.Updated += (_, update) => { if (update.State == OtaTaskState.Succeeded) completion = update; };
    var start = await runner.StartAsync(task);
    Assert(start.State == OtaTaskState.Running && fakeMqtt.Published.Count == 1, "任务运行器未发送升级请求。");
    fakeMqtt.Inject("ucchip/up/sgw/704027/1", "{\"cmd\":6,\"old_ver\":2,\"new_ver\":1,\"dev_type\":\"gateway\",\"prompt\":\"upgrade process has end!\"}");
    await Task.Delay(10);
    Assert(completion is null && runner.HasActiveTask, "最终结果中的版本方向不匹配时不得错误结束任务。 ");
    fakeMqtt.Inject("ucchip/up/sgw/704027/1", "{\"cmd\":6,\"old_ver\":1,\"new_ver\":2,\"dev_type\":\"gateway\",\"prompt\":\"upgrade process has end!\"}");
    await Task.Delay(10);
    Assert(completion is not null && !runner.HasActiveTask, "传统模式未按最终结果结束任务。");

    var ecoTask = new OtaTask
    {
        Mode = OtaMode.EcoLink,
        DeviceType = DeviceType.Gateway,
        GatewayId = task.GatewayId,
        Target = task.Target,
        OldVersion = task.OldVersion,
        NewVersion = task.NewVersion,
        PatchPath = task.PatchPath,
        PatchUrl = task.PatchUrl,
        PatchMd5 = task.PatchMd5,
    };
    await using var ecoMqtt = new FakeMqttTransport();
    await using var ecoRunner = new OtaTaskRunner(ecoMqtt, new EcoLinkProtocolProfile(), new InMemoryTaskSequenceStore(), pollingOptions: new OtaPollingOptions(TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(20), TimeSpan.FromMilliseconds(20), TimeSpan.FromSeconds(1)));
    var ecoStart = await ecoRunner.StartAsync(ecoTask);
    Assert(ecoStart.State == OtaTaskState.Running, "EcoLink 任务未启动。");
    Assert(ecoRunner.PausePolling() && ecoRunner.IsPollingPaused, "EcoLink 状态轮询应可暂停。");
    Assert(ecoRunner.ResumePolling() && !ecoRunner.IsPollingPaused, "EcoLink 状态轮询应可恢复。");
    await WaitUntilAsync(() => ecoMqtt.Published.Count >= 2, TimeSpan.FromSeconds(1));
    var firstStatusQuery = ecoMqtt.Published[1];
    var firstStatusSequence = int.Parse(firstStatusQuery.Topic.Split('/')[^1]);
    ecoMqtt.Inject("ucchip/up/sgw/704027/1",
        $"{{\"cmd\":9,\"ota_status\":{{\"query_seq\":{firstStatusSequence},\"task_seq\":1,\"session_id\":7,\"result\":\"OK\",\"status\":\"RUNNING\",\"stage\":\"TRANSFER\"}}}}");
    await WaitUntilAsync(() => ecoMqtt.Published.Count >= 3, TimeSpan.FromSeconds(1));
    var boundStatusQuery = ecoMqtt.Published[2];
    var boundStatusSequence = int.Parse(boundStatusQuery.Topic.Split('/')[^1]);
    Assert(boundStatusQuery.GetPayloadAsUtf8().Contains("\"session_id\":7", StringComparison.Ordinal),
        "首次状态响应的真实 Session ID 未绑定到后续查询。");
    ecoMqtt.Inject("ucchip/up/sgw/704027/1",
        $"{{\"cmd\":9,\"ota_status\":{{\"query_seq\":{boundStatusSequence},\"task_seq\":1,\"session_id\":8,\"result\":\"OK\",\"status\":\"SUCCESS\",\"stage\":\"FINISHED\"}}}}");
    await Task.Delay(20);
    Assert(ecoRunner.HasActiveTask, "错误 Session ID 的状态响应不应结束任务。");
    ecoMqtt.Inject("ucchip/up/sgw/704027/1",
        $"{{\"cmd\":9,\"ota_status\":{{\"query_seq\":{boundStatusSequence},\"task_seq\":1,\"session_id\":7,\"result\":\"OK\",\"status\":\"SUCCESS\",\"stage\":\"FINISHED\"}}}}");
    await WaitUntilAsync(() => !ecoRunner.HasActiveTask, TimeSpan.FromSeconds(1));
    Assert(!ecoRunner.HasActiveTask, "EcoLink 模式未按状态轮询终态结束任务。");

    await using var ackMqtt = new FakeMqttTransport();
    await using var ackRunner = new OtaTaskRunner(
        ackMqtt,
        new EcoLinkProtocolProfile(),
        new InMemoryTaskSequenceStore(),
        pollingOptions: new OtaPollingOptions(
            TimeSpan.FromMilliseconds(5),
            TimeSpan.FromMilliseconds(10),
            TimeSpan.FromMilliseconds(10),
            TimeSpan.FromSeconds(1),
            TimeSpan.FromSeconds(1)));
    OtaExecutionUpdate? acceptedUpdate = null;
    ackRunner.Updated += (_, update) =>
    {
        if (update.RequestAck?.Accepted == true) acceptedUpdate = update;
    };
    Assert((await ackRunner.StartAsync(ecoTask)).State == OtaTaskState.Running,
        "cmd=10 受理测试任务未启动。 ");
    ackMqtt.Inject("ucchip/up/sgw/704027/1",
        "[{\"cmd\":10,\"ver\":\"v2.0\",\"ota_ack\":{\"task_seq\":1,\"session_id\":77,\"accepted\":1,\"duplicate\":1,\"result\":\"DUPLICATE\",\"status\":\"RUNNING\",\"reason\":\"\"}}]");
    await WaitUntilAsync(() => acceptedUpdate is not null && ackMqtt.Published.Count >= 2, TimeSpan.FromSeconds(1));
    Assert(acceptedUpdate?.Message.Contains("命中幂等记录", StringComparison.Ordinal) == true
        && ackMqtt.Published[1].GetPayloadAsUtf8().Contains("\"session_id\":77", StringComparison.Ordinal),
        "DUPLICATE 应答应绑定原 SID、提示幂等命中并继续 cmd=8/9 闭环。 ");
    var ackStatusSequence = int.Parse(ackMqtt.Published[1].Topic.Split('/')[^1]);
    ackMqtt.Inject("ucchip/up/sgw/704027/1",
        $"{{\"cmd\":9,\"ota_status\":{{\"query_seq\":{ackStatusSequence},\"task_seq\":1,\"session_id\":77,\"result\":\"OK\",\"status\":\"SUCCESS\",\"stage\":\"FINISHED\"}}}}");
    await WaitUntilAsync(() => !ackRunner.HasActiveTask, TimeSpan.FromSeconds(1));

    await using var rejectedMqtt = new FakeMqttTransport();
    await using var rejectedRunner = new OtaTaskRunner(
        rejectedMqtt,
        new EcoLinkProtocolProfile(),
        new InMemoryTaskSequenceStore(),
        pollingOptions: new OtaPollingOptions(
            TimeSpan.FromMilliseconds(5),
            TimeSpan.FromMilliseconds(10),
            TimeSpan.FromMilliseconds(10),
            TimeSpan.FromSeconds(1),
            TimeSpan.FromSeconds(1)));
    OtaExecutionUpdate? rejectedUpdate = null;
    rejectedRunner.Updated += (_, update) =>
    {
        if (update.State == OtaTaskState.Failed) rejectedUpdate = update;
    };
    Assert((await rejectedRunner.StartAsync(ecoTask)).State == OtaTaskState.Running,
        "cmd=10 拒绝测试任务未启动。 ");
    rejectedMqtt.Inject("ucchip/up/sgw/704027/1",
        "{\"cmd\":10,\"ver\":\"v2.0\",\"ota_ack\":{\"task_seq\":1,\"session_id\":0,\"accepted\":0,\"duplicate\":0,\"result\":\"REJECTED\",\"status\":\"UNKNOWN\",\"reason\":\"TASK_SEQ_CONFLICT\"}}");
    await WaitUntilAsync(() => !rejectedRunner.HasActiveTask && rejectedUpdate is not null, TimeSpan.FromSeconds(1));
    Assert(rejectedMqtt.Published.Count == 1
        && rejectedUpdate?.Message.Contains("升级请求未受理：TASK_SEQ_CONFLICT", StringComparison.Ordinal) == true,
        "TASK_SEQ_CONFLICT 必须立即停止，不能自动换序号或重发。 ");

    await using var cancelMqtt = new FakeMqttTransport();
    await using var cancelRunner = new OtaTaskRunner(
        cancelMqtt,
        new EcoLinkProtocolProfile(),
        new InMemoryTaskSequenceStore(),
        pollingOptions: new OtaPollingOptions(
            TimeSpan.FromSeconds(1),
            TimeSpan.FromSeconds(1),
            TimeSpan.FromSeconds(1),
            TimeSpan.FromSeconds(1)));
    Assert((await cancelRunner.StartAsync(ecoTask)).State == OtaTaskState.Running,
        "取消测试任务未启动。");
    Assert(cancelRunner.PausePolling(), "取消测试任务未能暂停轮询。");
    await cancelRunner.CancelAndNotifyGatewayAsync();
    Assert(!cancelRunner.HasActiveTask && cancelMqtt.Published.Count == 2,
        "取消任务后应立即释放活动任务并发送 Gateway 取消请求。");
    Assert(cancelMqtt.Published[^1].GetPayloadAsUtf8().Contains("\"active\":0", StringComparison.Ordinal),
        "Gateway 取消请求未携带 active=0。");

    await using var failedMqtt = new FakeMqttTransport();
    await using var failedRunner = new OtaTaskRunner(
        failedMqtt,
        new EcoLinkProtocolProfile(),
        new InMemoryTaskSequenceStore(),
        pollingOptions: new OtaPollingOptions(
            TimeSpan.FromMilliseconds(5),
            TimeSpan.FromMilliseconds(20),
            TimeSpan.FromMilliseconds(20),
            TimeSpan.FromSeconds(1)));
    var failedUpdateObservedInactive = false;
    failedRunner.Updated += (_, update) =>
    {
        if (update.State == OtaTaskState.Failed)
        {
            failedUpdateObservedInactive = !failedRunner.HasActiveTask;
        }
    };
    Assert((await failedRunner.StartAsync(ecoTask)).State == OtaTaskState.Running, "失败终态测试任务未启动。");
    await WaitUntilAsync(() => failedMqtt.Published.Count >= 2, TimeSpan.FromSeconds(1));
    var failedStatusQuery = failedMqtt.Published[1];
    var failedStatusSequence = int.Parse(failedStatusQuery.Topic.Split('/')[^1]);
    failedMqtt.Inject("ucchip/up/sgw/704027/1",
        $"{{\"cmd\":9,\"ota_status\":{{\"query_seq\":{failedStatusSequence},\"task_seq\":1,\"session_id\":9,\"result\":\"OK\",\"status\":\"FAILED\",\"stage\":\"REPAIR\"}}}}");
    await WaitUntilAsync(() => !failedRunner.HasActiveTask, TimeSpan.FromSeconds(1));
    await WaitUntilAsync(() => failedMqtt.Published.Count >= 3, TimeSpan.FromSeconds(1));
    var publishedAfterFailure = failedMqtt.Published.Count;
    await Task.Delay(80);
    Assert(failedUpdateObservedInactive, "失败终态通知界面前应先释放活动任务。");
    Assert(failedMqtt.Published.Count == publishedAfterFailure, "失败终态后仍继续发送状态查询。");
    Assert(failedMqtt.Published[^1].GetPayloadAsUtf8().Contains("\"active\":0", StringComparison.Ordinal),
        "失败终态后应向 Gateway 发送 active=0 取消请求。");

    await using var subtaskFailedMqtt = new FakeMqttTransport();
    await using var subtaskFailedRunner = new OtaTaskRunner(
        subtaskFailedMqtt,
        new EcoLinkProtocolProfile(),
        new InMemoryTaskSequenceStore(),
        pollingOptions: new OtaPollingOptions(
            TimeSpan.FromMilliseconds(5),
            TimeSpan.FromMilliseconds(20),
            TimeSpan.FromMilliseconds(20),
            TimeSpan.FromSeconds(1)));
    OtaExecutionUpdate? subtaskFailure = null;
    subtaskFailedRunner.Updated += (_, update) =>
    {
        if (update.State == OtaTaskState.Failed) subtaskFailure = update;
    };
    Assert((await subtaskFailedRunner.StartAsync(ecoTask)).State == OtaTaskState.Running,
        "子任务失败测试任务未启动。");
    await WaitUntilAsync(() => subtaskFailedMqtt.Published.Count >= 2, TimeSpan.FromSeconds(1));
    var subtaskStatusSequence = int.Parse(subtaskFailedMqtt.Published[1].Topic.Split('/')[^1]);
    subtaskFailedMqtt.Inject("ucchip/up/sgw/704027/1",
        $"{{\"cmd\":9,\"ota_status\":{{\"query_seq\":{subtaskStatusSequence},\"task_seq\":1,\"session_id\":10,\"result\":\"OK\",\"status\":\"RUNNING\",\"stage\":\"REPAIR\",\"subtasks\":[{{\"extender_id\":1821373,\"stage\":\"REPAIR\",\"result\":\"FAILED\",\"reason\":\"DOWNSTREAM_FAILED\"}}]}}}}");
    await WaitUntilAsync(() => !subtaskFailedRunner.HasActiveTask && subtaskFailedMqtt.Published.Count >= 3, TimeSpan.FromSeconds(1));
    Assert(subtaskFailure?.Message.Contains("已停止状态轮询", StringComparison.Ordinal) == true
        && subtaskFailedMqtt.Published[^1].GetPayloadAsUtf8().Contains("\"active\":0", StringComparison.Ordinal),
        "顶层仍为 RUNNING 时，明确的子任务失败也应停止轮询并取消 Gateway 任务。");

    await using var partialFailedMqtt = new FakeMqttTransport();
    await using var partialFailedRunner = new OtaTaskRunner(
        partialFailedMqtt,
        new EcoLinkProtocolProfile(),
        new InMemoryTaskSequenceStore(),
        pollingOptions: new OtaPollingOptions(
            TimeSpan.FromMilliseconds(5),
            TimeSpan.FromMilliseconds(20),
            TimeSpan.FromMilliseconds(20),
            TimeSpan.FromSeconds(1)));
    var partialFailureStillRunning = false;
    OtaExecutionUpdate? aggregateFailure = null;
    partialFailedRunner.Updated += (_, update) =>
    {
        if (update.State == OtaTaskState.Running &&
            update.Message.Contains("等待全部 Extender 完成", StringComparison.Ordinal))
        {
            partialFailureStillRunning = true;
        }
        if (update.State == OtaTaskState.Failed) aggregateFailure = update;
    };
    Assert((await partialFailedRunner.StartAsync(ecoTask)).State == OtaTaskState.Running,
        "多 Extender 部分失败测试任务未启动。");
    await WaitUntilAsync(() => partialFailedMqtt.Published.Count >= 2, TimeSpan.FromSeconds(1));
    var partialStatusSequence = int.Parse(partialFailedMqtt.Published[1].Topic.Split('/')[^1]);
    partialFailedMqtt.Inject("ucchip/up/sgw/704027/1",
        $"{{\"cmd\":9,\"ota_status\":{{\"query_seq\":{partialStatusSequence},\"task_seq\":1,\"session_id\":11,\"result\":\"OK\",\"status\":\"RUNNING\",\"stage\":\"PROGRAM\",\"subtasks\":[{{\"extender_id\":1821373,\"stage\":\"PROGRAM\",\"result\":\"FAILED\",\"reason\":\"FLASH_WRITE_FAILED\"}},{{\"extender_id\":1821362,\"stage\":\"PROGRAM\",\"result\":\"RUNNING\",\"reason\":\"\"}}]}}}}");
    await WaitUntilAsync(() => partialFailureStillRunning && partialFailedMqtt.Published.Count >= 3, TimeSpan.FromSeconds(1));
    Assert(partialFailedRunner.HasActiveTask && aggregateFailure is null,
        "一个 Extender 失败但另一个仍运行时，不应提前结束整个升级任务。");
    var aggregateStatusSequence = int.Parse(partialFailedMqtt.Published[^1].Topic.Split('/')[^1]);
    partialFailedMqtt.Inject("ucchip/up/sgw/704027/1",
        $"{{\"cmd\":9,\"ota_status\":{{\"query_seq\":{aggregateStatusSequence},\"task_seq\":1,\"session_id\":11,\"result\":\"OK\",\"status\":\"RUNNING\",\"stage\":\"FINISHED\",\"subtasks\":[{{\"extender_id\":1821373,\"stage\":\"PROGRAM\",\"result\":\"FAILED\",\"reason\":\"FLASH_WRITE_FAILED\"}},{{\"extender_id\":1821362,\"stage\":\"FINISHED\",\"result\":\"SUCCESS\",\"reason\":\"\"}}]}}}}");
    await WaitUntilAsync(() => !partialFailedRunner.HasActiveTask && aggregateFailure is not null, TimeSpan.FromSeconds(1));
    Assert(aggregateFailure?.Message.Contains("Extender 1821373 子任务失败", StringComparison.Ordinal) == true,
        "所有 Extender 进入终态后，应汇总失败 Extender 并结束任务。");

    await using var partialSuccessMqtt = new FakeMqttTransport();
    await using var partialSuccessRunner = new OtaTaskRunner(
        partialSuccessMqtt,
        new EcoLinkProtocolProfile(),
        new InMemoryTaskSequenceStore(),
        pollingOptions: new OtaPollingOptions(
            TimeSpan.FromMilliseconds(5),
            TimeSpan.FromMilliseconds(20),
            TimeSpan.FromMilliseconds(20),
            TimeSpan.FromSeconds(1)));
    OtaExecutionUpdate? partialSuccessUpdate = null;
    partialSuccessRunner.Updated += (_, update) =>
    {
        if (update.State == OtaTaskState.PartiallySucceeded) partialSuccessUpdate = update;
    };
    Assert((await partialSuccessRunner.StartAsync(ecoTask)).State == OtaTaskState.Running,
        "部分成功终态测试任务未启动。");
    await WaitUntilAsync(() => partialSuccessMqtt.Published.Count >= 2, TimeSpan.FromSeconds(1));
    var partialSuccessSequence = int.Parse(partialSuccessMqtt.Published[1].Topic.Split('/')[^1]);
    partialSuccessMqtt.Inject("ucchip/up/sgw/704027/1",
        $"{{\"cmd\":9,\"ota_status\":{{\"query_seq\":{partialSuccessSequence},\"task_seq\":1,\"session_id\":12,\"result\":\"OK\",\"status\":\"PARTIAL_SUCCESS\",\"stage\":\"FINISHED\",\"node_retry_count\":1,\"retry_round\":1,\"target_total\":5,\"target_success\":4,\"target_failed\":1,\"failed_node_list\":[{{\"extender_id\":51890,\"node_type\":5,\"node_id\":64385}}]}}}}");
    await WaitUntilAsync(() => !partialSuccessRunner.HasActiveTask && partialSuccessUpdate is not null, TimeSpan.FromSeconds(1));
    Assert(partialSuccessUpdate?.GatewayStatus?.FailedNodes.Count == 1
        && partialSuccessUpdate.Message.Contains("已暂停循环和后续队列任务", StringComparison.Ordinal)
        && partialSuccessMqtt.Published.Count(message =>
            message.GetPayloadAsUtf8().Contains("\"active\":0", StringComparison.Ordinal)) == 0,
        "PARTIAL_SUCCESS 必须作为独立终态停止轮询、展示失败名单，且不能发送取消请求。");

    await using var finalFailedMqtt = new FakeMqttTransport();
    await using var finalFailedRunner = new OtaTaskRunner(
        finalFailedMqtt,
        new EcoLinkProtocolProfile(),
        new InMemoryTaskSequenceStore(),
        pollingOptions: new OtaPollingOptions(
            TimeSpan.FromSeconds(1),
            TimeSpan.FromSeconds(1),
            TimeSpan.FromSeconds(1),
            TimeSpan.FromSeconds(1)));
    Assert((await finalFailedRunner.StartAsync(ecoTask)).State == OtaTaskState.Running,
        "最终失败上报测试任务未启动。");
    finalFailedMqtt.Inject("ucchip/up/sgw/704027/1",
        "{\"cmd\":6,\"seq\":1,\"old_ver\":1,\"new_ver\":2,\"dev_type\":\"gateway\",\"prompt\":\"upgrade failed\"}");
    await WaitUntilAsync(() => !finalFailedRunner.HasActiveTask && finalFailedMqtt.Published.Count >= 2, TimeSpan.FromSeconds(1));
    Assert(finalFailedMqtt.Published[^1].GetPayloadAsUtf8().Contains("\"active\":0", StringComparison.Ordinal),
        "EcoLink 明确失败终态上报后不应继续轮询，应立即发送 Gateway 取消请求。");

    await using var delayedMqtt = new FakeMqttTransport();
    await using var delayedRunner = new OtaTaskRunner(
        delayedMqtt,
        new EcoLinkProtocolProfile(),
        new InMemoryTaskSequenceStore(),
        pollingOptions: new OtaPollingOptions(
            TimeSpan.FromMilliseconds(5),
            TimeSpan.FromMilliseconds(5),
            TimeSpan.FromMilliseconds(5),
            TimeSpan.FromMilliseconds(10)));
    OtaExecutionUpdate? delayedTerminal = null;
    delayedRunner.Updated += (_, update) =>
    {
        if (update.State is OtaTaskState.Succeeded or OtaTaskState.Failed)
        {
            delayedTerminal = update;
        }
    };
    Assert((await delayedRunner.StartAsync(ecoTask)).State == OtaTaskState.Running, "延迟状态响应测试任务未启动。");
    await WaitUntilAsync(() => delayedMqtt.Published.Count >= 3, TimeSpan.FromSeconds(1));
    var delayedStatusQuery = delayedMqtt.Published[1];
    var delayedStatusSequence = int.Parse(delayedStatusQuery.Topic.Split('/')[^1]);
    delayedMqtt.Inject("ucchip/up/sgw/704027/1",
        $"{{\"cmd\":9,\"ota_status\":{{\"query_seq\":{delayedStatusSequence},\"task_seq\":1,\"session_id\":11,\"result\":\"OK\",\"status\":\"SUCCESS\",\"stage\":\"FINISHED\"}}}}");
    await WaitUntilAsync(() => !delayedRunner.HasActiveTask, TimeSpan.FromSeconds(1));
    Assert(delayedTerminal?.State == OtaTaskState.Succeeded,
        "已超时查询的延迟状态响应应恢复任务并识别终态。");

    await using var silentMqtt = new FakeMqttTransport();
    await using var silentRunner = new OtaTaskRunner(
        silentMqtt,
        new EcoLinkProtocolProfile(),
        new InMemoryTaskSequenceStore(),
        pollingOptions: new OtaPollingOptions(
            TimeSpan.FromMilliseconds(5),
            TimeSpan.FromMilliseconds(5),
            TimeSpan.FromMilliseconds(5),
            TimeSpan.FromMilliseconds(10)));
    OtaExecutionUpdate? silentFailure = null;
    OtaExecutionUpdate? silentWarning = null;
    silentRunner.Updated += (_, update) =>
    {
        if (update.State == OtaTaskState.Failed)
        {
            silentFailure = update;
        }
        if (update.Message.Contains("当前任务状态未知", StringComparison.Ordinal))
        {
            silentWarning = update;
        }
    };
    Assert((await silentRunner.StartAsync(ecoTask)).State == OtaTaskState.Running, "无响应状态查询测试任务未启动。");
    await WaitUntilAsync(() => silentMqtt.Published.Count >= 5, TimeSpan.FromSeconds(1));
    Assert(silentRunner.HasActiveTask && silentFailure is null,
        "状态查询无响应不应直接判定下游升级失败。");
    Assert(silentWarning is not null,
        "启动应答和状态查询均无响应时，应提示任务状态未知并继续查询，不能据此重发。 ");
    await silentRunner.CancelAsync();

    await using var missingMqtt = new FakeMqttTransport();
    await using var missingRunner = new OtaTaskRunner(
        missingMqtt,
        new EcoLinkProtocolProfile(),
        new InMemoryTaskSequenceStore(),
        pollingOptions: new OtaPollingOptions(
            TimeSpan.FromMilliseconds(5),
            TimeSpan.FromMilliseconds(5),
            TimeSpan.FromMilliseconds(5),
            TimeSpan.FromSeconds(1)));
    Assert((await missingRunner.StartAsync(ecoTask)).State == OtaTaskState.Running, "TASK_NOT_FOUND 测试任务未启动。");
    for (var attempt = 0; attempt < 3; attempt++)
    {
        var queryIndex = attempt * 2 + 1;
        await WaitUntilAsync(() => missingMqtt.Published.Count > queryIndex, TimeSpan.FromSeconds(1));
        var queryMessage = missingMqtt.Published[queryIndex];
        var querySequence = int.Parse(queryMessage.Topic.Split('/')[^1]);
        missingMqtt.Inject("ucchip/up/sgw/704027/1",
            $"{{\"cmd\":9,\"ota_status\":{{\"query_seq\":{querySequence},\"task_seq\":1,\"session_id\":0,\"result\":\"TASK_NOT_FOUND\",\"status\":\"UNKNOWN\",\"stage\":\"UNKNOWN\"}}}}");
        if (attempt < 2)
        {
            await WaitUntilAsync(() => missingMqtt.Published.Count > queryIndex + 1, TimeSpan.FromSeconds(1));
            var retry = missingMqtt.Published[queryIndex + 1];
            Assert(retry.Topic == missingMqtt.Published[0].Topic
                && retry.GetPayloadAsUtf8() == missingMqtt.Published[0].GetPayloadAsUtf8(),
                "启动请求重发必须复用原主题序号并保持全部业务参数逐字节一致。 ");
        }
    }
    await WaitUntilAsync(() => !missingRunner.HasActiveTask, TimeSpan.FromSeconds(1));
    Assert(!missingRunner.HasActiveTask
        && missingMqtt.Published.Count(message =>
            message.GetPayloadAsUtf8().Contains("\"cmd\":5", StringComparison.Ordinal) &&
            message.GetPayloadAsUtf8().Contains("\"active\":1", StringComparison.Ordinal)) == 3,
        "连续三次未确认后应区分为任务未建立，并将同一启动请求总尝试次数限制为 3 次。 ");

    var timeoutTask = new OtaTask
    {
        Mode = OtaMode.Traditional,
        DeviceType = DeviceType.Gateway,
        GatewayId = task.GatewayId,
        Target = task.Target,
        OldVersion = task.OldVersion,
        NewVersion = task.NewVersion,
        PatchPath = task.PatchPath,
        PatchUrl = task.PatchUrl,
        PatchMd5 = task.PatchMd5,
        Timeout = TimeSpan.FromMilliseconds(50),
    };
    await using var timeoutMqtt = new FakeMqttTransport();
    await using var timeoutRunner = new OtaTaskRunner(timeoutMqtt, new TraditionalProtocolProfile(), new InMemoryTaskSequenceStore());
    OtaExecutionUpdate? timeout = null;
    timeoutRunner.Updated += (_, update) => { if (update.State == OtaTaskState.TimedOut) timeout = update; };
    Assert((await timeoutRunner.StartAsync(timeoutTask)).State == OtaTaskState.Running, "超时任务未启动。");
    await Task.Delay(120);
    Assert(timeout is not null && !timeoutRunner.HasActiveTask, "未收到最终结果时任务应自动超时。 ");
}

static async Task VerifyDeviceDiscoveryAsync()
{
    Assert(OtaMessageCodec.TryParseGatewayAuthListPage(
        "{\"cmd\":3,\"auth_num\":0}",
        out var emptyExtenders) && emptyExtenders.Count == 0,
        "Extender 空列表解析错误。");
    Assert(OtaMessageCodec.TryParseGatewayAuthListPage(
            "{\"cmd\":3,\"auth_num\":1,\"101\":{\"detail\":\"legacy\"}}",
            out var legacyExtenders) && legacyExtenders.Count == 1 &&
            legacyExtenders[0].DeviceType == 0 && legacyExtenders[0].SoftwareVersion == 0,
        "缺少智能化字段的鉴权列表应继续用于发现，类型和版本按未知处理。");
    Assert(OtaMessageCodec.TryParseGatewayAuthListPage(
            "{\"cmd\":3,\"ver\":\"v2.0\",\"auth_num\":3,\"51890\":{\"device_type\":2,\"software_version\":1},\"981\":{\"device_type\":0,\"software_version\":1},\"51901\":{\"device_type\":2,\"software_version\":1}}",
            out var mixedExtenders) && mixedExtenders.Count == 3 &&
            mixedExtenders.Where(item => item.DeviceType == OtaMessageCodec.GatewayAuthSyncDeviceType)
                .Select(item => item.ExtenderId).SequenceEqual(new uint[] { 51890, 51901 }),
        "Gateway 鉴权类型 2 应识别出两个同步端；WIoTa 应用帧的 ExtenderS=3 不能用于筛选鉴权列表。");
    Assert(OtaMessageCodec.TryParseGatewayBasicInfo(
            "{\"cmd\":3,\"src\":704027,\"base\":{\"dev_id\":704027,\"ota_software_version\":2,\"sw_ver\":\"v1.3.1\"}}",
            out var gatewayInfo) && gatewayInfo is not null &&
            gatewayInfo.GatewayId == 704027 && gatewayInfo.SoftwareVersion == 2,
        "Gateway 基础信息中的 OTA 软件版本解析错误。");
    Assert(OtaMessageCodec.TryParseGatewayBasicInfo(
            "{\"cmd\":3,\"base\":{\"dev_id\":704027,\"sw_ver\":\"v2\"}}",
            out gatewayInfo) && gatewayInfo?.SoftwareVersion == 2,
        "Gateway 基础信息应兼容无小数点的 vN 版本字符串。");
    Assert(!OtaMessageCodec.TryParseGatewayBasicInfo(
            "{\"cmd\":3,\"base\":{\"dev_id\":704027,\"sw_ver\":\"v1.3.1\"}}",
            out _),
        "产品语义版本不能被误当成 OTA 单字节软件版本。");
    Assert(!OtaMessageCodec.TryParseGatewayAuthListPage(
            "{\"cmd\":\"legacy\",\"auth_num\":0}",
            out _),
        "旧 Gateway 的异常鉴权载荷不应抛出异常。");
    var nodeQuery = OtaMessageCodec.CreateAsyncNodeListQuery("704027", 7, 101);
    Assert(OtaMessageCodec.TryParseUserDataQuery(nodeQuery.JsonPayload, out var queryExtenderId, out var queryCommand) &&
           queryExtenderId == 101 && queryCommand == OtaMessageCodec.AsyncNodeListQueryCommand &&
           nodeQuery.JsonPayload.Contains("\"cmd\":100", StringComparison.Ordinal) &&
           nodeQuery.JsonPayload.Contains("\"dst\":101", StringComparison.Ordinal) &&
           nodeQuery.JsonPayload.Contains("\"fmt\":\"hex\"", StringComparison.Ordinal) &&
           nodeQuery.JsonPayload.Contains("\"uc\":\"000608\"", StringComparison.Ordinal),
        "cmd=100/0x18 Node 列表请求编码错误。");
    Assert(!OtaMessageCodec.TryParseUserDataQuery(
               "{\"cmd\":100,\"dst\":101,\"fmt\":\"hex\",\"uc\":\"C00104\"}", out _, out _),
        "旧版 0x0E 应用查询帧不得被识别为 2.0 请求。");
    var statusQuery = OtaMessageCodec.CreateAsyncStatusQuery("704027", 8, 101);
    Assert(OtaMessageCodec.TryParseUserDataQuery(statusQuery.JsonPayload, out queryExtenderId, out queryCommand) &&
           queryExtenderId == 101 && queryCommand == OtaMessageCodec.AsyncStatusQueryCommand &&
           statusQuery.JsonPayload.Contains("\"uc\":\"C00908\"", StringComparison.Ordinal),
        "cmd=100/0x27 信息请求编码错误。");

    const string documentedNodeFrameHex = "49260034120E0200010204011041170502200001";
    Assert(OtaMessageCodec.TryParseAsyncNodeListResponse(
            CreateUserDataResponse(101, documentedNodeFrameHex, "hex"),
            out var documentedNodes) && documentedNodes is not null &&
           documentedNodes.AsyncAddress == 0x1234 && documentedNodes.PageIndex == 0 &&
           documentedNodes.PageCount == 1 && documentedNodes.TotalCount == 2 && documentedNodes.Nodes.Count == 2 &&
           documentedNodes.Nodes[0] == new GatewayNodeInfo(0x1001, 4, 23, -65) &&
           documentedNodes.Nodes[1] == new GatewayNodeInfo(0x2002, 5, 1, 0),
        "文档 Hex Node 示例解析、大小端或 RSSI 转换错误。");
    Assert(OtaMessageCodec.TryParseAsyncNodeListResponse(
            CreateUserDataResponse(
                101,
                Convert.ToBase64String(Convert.FromHexString(documentedNodeFrameHex)),
                "base64"),
            out var base64Nodes) && base64Nodes?.Nodes.Count == 2,
        "文档 Base64 Node 响应解析错误。");
    var packetNumberNodeFrameHex = "5926007F" + documentedNodeFrameHex[6..];
    var fullOptionalNodeFrameHex = "5F26007F341201341205" + documentedNodeFrameHex[10..];
    Assert(OtaMessageCodec.TryParseAsyncNodeListResponse(
               CreateUserDataResponse(101, packetNumberNodeFrameHex, "hex"), out var packetNodes) &&
           packetNodes?.Nodes.Count == 2 &&
           OtaMessageCodec.TryParseAsyncNodeListResponse(
               CreateUserDataResponse(101, fullOptionalNodeFrameHex, "hex"), out var optionalNodes) &&
           optionalNodes?.Nodes.Count == 2,
        "2.0 应用帧可选包序号、目的地址和唤醒周期必须按属性位顺序解析。");
    Assert(!OtaMessageCodec.TryParseAsyncNodeListResponse(
               CreateUserDataResponse(101, "5F26007F341201341200" + documentedNodeFrameHex[10..], "hex"), out _) &&
           !OtaMessageCodec.TryParseAsyncNodeListResponse(
               CreateUserDataResponse(101, "7926007F" + documentedNodeFrameHex[6..], "hex"), out _) &&
           !OtaMessageCodec.TryParseAsyncNodeListResponse(
               CreateUserDataResponse(101, "59260000" + documentedNodeFrameHex[6..], "hex"), out _),
        "非法唤醒周期、保留属性位和零包序号必须拒绝。");
    const string documentedStatusFrameHex = "092A003412060146FB010203";
    Assert(OtaMessageCodec.TryParseAsyncStatusResponse(
            CreateUserDataResponse(101, documentedStatusFrameHex, "hex"),
            out var documentedStatus) && documentedStatus is not null &&
           documentedStatus.SyncSoftwareVersion == 1 && documentedStatus.SyncRssi == -70 &&
           documentedStatus.SyncSnr == -5 && documentedStatus.AsyncSoftwareVersion == 1 &&
           documentedStatus.OnlineCount == 2 && documentedStatus.TotalCount == 3,
        "2.0 协议 0x28 信息响应示例解析错误。");
    Assert(!OtaMessageCodec.TryParseAsyncStatusResponse(
            CreateUserDataResponse(101, "2912003412060146FB010203", "hex"),
            out _),
        "旧版状态响应不得被误当成 0x28 响应。");
    const string actualArrayStatusResponse = "[{\"cmd\":100,\"ver\":\"v2.0\",\"src\":1821373,\"fmt\":\"hex\",\"data\":\"092A00BDCA06000000010508\"}]";
    Assert(OtaMessageCodec.TryParseAsyncStatusResponse(actualArrayStatusResponse, out var arrayStatus) &&
           arrayStatus is not null &&
           arrayStatus.ExtenderId == 1821373 &&
           arrayStatus.AsyncAddress == 0xCABD &&
           arrayStatus.AsyncSoftwareVersion == 1 &&
           arrayStatus.OnlineCount == 5 &&
           arrayStatus.TotalCount == 8,
        "Gateway 数组包装的 0x28 上行响应解析错误。");
    Assert(OtaMessageCodec.TryParseAsyncStatusResponse(
               CreateUserDataResponse(101, BuildStatusFrame(1, 70, -5, 2, 200, 255), "hex"), out var largeStatus) &&
           largeStatus?.OnlineCount == 200 && largeStatus.TotalCount == 255,
        "2.0 Extender 信息响应的总设备数允许超过单页 50 项，最大为 255 项。");
    const string actualArrayNodeResponse = "[{\"cmd\":100,\"ver\":\"v2.0\",\"src\":1821373,\"fmt\":\"hex\",\"data\":\"492600BDCA2C0800010805B0D23A010581FB000005F2FA3A01058EFC3B0105B9FC3B01074B8C000007F687000005D5034701\"}]";
    Assert(OtaMessageCodec.TryParseAsyncNodeListResponse(actualArrayNodeResponse, out var arrayNodes) &&
           arrayNodes is not null &&
           arrayNodes.ExtenderId == 1821373 &&
           arrayNodes.AsyncAddress == 0xCABD &&
           arrayNodes.Nodes.Count == 8 &&
           arrayNodes.Nodes[0] == new GatewayNodeInfo(0xD2B0, 5, 1, -58) &&
           arrayNodes.Nodes[^1] == new GatewayNodeInfo(0x03D5, 5, 1, -71),
        "Gateway 数组包装的 0x19 上行响应解析错误。");
    const string currentPagedNodeResponse = "[{\"cmd\":100,\"ver\":\"v2.0\",\"src\":51890,\"fmt\":\"hex\",\"data\":\"492600B2CA360A00010A05E8EE000005B3E200000587B30000074B8C00000555E5000005B9FC3A0105F2FA3A0105B0D23A01058EFC3A0106D5033A01\"}]";
    Assert(OtaMessageCodec.TryParseAsyncNodeListResponse(currentPagedNodeResponse, out var currentPagedNodes) &&
           currentPagedNodes is not null && currentPagedNodes.ExtenderId == 51890 &&
           currentPagedNodes.AsyncAddress == 0xCAB2 && currentPagedNodes.PageIndex == 0 &&
           currentPagedNodes.PageCount == 1 && currentPagedNodes.TotalCount == 10 &&
           currentPagedNodes.Nodes.Count == 10 && currentPagedNodes.Nodes.Count(node => node.IsOnline) == 5,
        "实机数据按 2.0 帧头重编码后，54 字节分页 0x19 响应应解析为10个节点，其中5个在线。");
    const string duplicateIdAcrossTypesResponse = "[{\"cmd\":100,\"ver\":\"v2.0\",\"src\":51890,\"fmt\":\"hex\",\"data\":\"492600B2CA3B0B00010B05E8EE000005B3E200000587B30000074B8C00000555E5000005B9FC3A0205F2FA3A0205B0D23A02058EFC3A0206D503390105D5030001\"}]";
    Assert(OtaMessageCodec.TryParseAsyncNodeListResponse(duplicateIdAcrossTypesResponse, out var duplicateIdAcrossTypes) &&
           duplicateIdAcrossTypes is not null && duplicateIdAcrossTypes.Nodes.Count == 11 &&
           duplicateIdAcrossTypes.Nodes.Count(node => node.NodeId == 981) == 2 &&
           duplicateIdAcrossTypes.Nodes.Where(node => node.NodeId == 981).Select(node => node.NodeType).Order().SequenceEqual([(byte)5, (byte)6]),
        "2 字节 Node ID 仅在同一设备类型内唯一；相同 ID、不同设备类型必须允许解析。");
    const string legacyNonPagedNodeResponse = "[{\"cmd\":100,\"ver\":\"v2.0\",\"src\":51912,\"fmt\":\"hex\",\"data\":\"492600C8CA10030587B33B01053B123A0105A4ED3B01\"}]";
    Assert(!OtaMessageCodec.TryParseAsyncNodeListResponse(
               legacyNonPagedNodeResponse,
               out _,
               out var legacySource,
               out var legacyFormatError) &&
           legacySource == 51912 &&
           legacyFormatError?.Contains("缺少 2.0 协议的4字节分页头", StringComparison.Ordinal) == true,
        "非分页 0x19 响应不得静默兼容。 ");
    var ackAndNodeArray = $"[{{\"cmd\":100,\"src\":704027,\"uc\":{{\"res\":\"suc\"}}}},{CreateUserDataResponse(101, documentedNodeFrameHex, "hex")}]";
    Assert(OtaMessageCodec.TryParseAsyncNodeListResponse(ackAndNodeArray, out var mixedArrayNodes) &&
           mixedArrayNodes?.Nodes.Count == 2,
        "同一数组中的发送 ACK 不应阻止后续 cmd=100 数据响应解析。");
    var multipleSourceNodeArray =
        $"[{CreateUserDataResponse(202, documentedNodeFrameHex, "hex")},{CreateUserDataResponse(101, documentedNodeFrameHex, "hex")}]";
    Assert(OtaMessageCodec.TryParseAsyncNodeListResponse(
            multipleSourceNodeArray,
            101,
            out var matchedSourceNodes,
            out var matchedSourceError) &&
           matchedSourceNodes?.ExtenderId == 101 &&
           matchedSourceError is null,
        "同一数组包含多个 Extender 的同命令响应时，必须按预期 Extender 匹配。");
    var malformedOtherSourceArray =
        $"[{CreateUserDataResponse(202, "%%%", "base64")},{CreateUserDataResponse(101, documentedNodeFrameHex, "hex")}]";
    Assert(OtaMessageCodec.TryParseAsyncNodeListResponse(
            malformedOtherSourceArray,
            101,
            out var nodesAfterMalformedOtherSource,
            out var malformedOtherSourceError) &&
           nodesAfterMalformedOtherSource?.ExtenderId == 101 &&
           malformedOtherSourceError is null,
        "其他 Extender 的畸形数组项不应阻止目标 Extender 的后续有效响应解析。");
    Assert(ProtocolVersionFormatter.Format(1) == "0.1" &&
           ProtocolVersionFormatter.Format(23) == "2.3" &&
           ProtocolVersionFormatter.FormatWithPrefix(0) == "未知版本",
        "协议原始版本字节的界面格式化错误。");
    Assert(!OtaMessageCodec.TryParseAsyncNodeListResponse(
            "{\"cmd\":100,\"src\":101,\"fmt\":\"hex\",\"uc\":{\"res\":\"success\"}}",
            out _),
        "仅含 uc.res 的 cmd=100 发送 ACK 必须忽略。");
    Assert(!OtaMessageCodec.TryParseAsyncNodeListResponse(
            CreateUserDataResponse(101, documentedNodeFrameHex, "string"), out _) &&
           !OtaMessageCodec.TryParseAsyncNodeListResponse(
               CreateUserDataResponse(101, "ABC", "hex"), out _) &&
           !OtaMessageCodec.TryParseAsyncNodeListResponse(
               CreateUserDataResponse(101, "%%%", "base64"), out _),
        "不支持的 fmt、奇数长度 Hex 和非法 Base64 必须拒绝。");
    Assert(!OtaMessageCodec.TryParseAsyncNodeListResponse(
               CreateUserDataResponse(101, "48260034120E0200010204011041170502200001", "hex"), out _) &&
           !OtaMessageCodec.TryParseAsyncNodeListResponse(
               CreateUserDataResponse(101, "E9110034120E0200010203011041170402200001", "hex"), out _) &&
           !OtaMessageCodec.TryParseAsyncNodeListResponse(
               CreateUserDataResponse(101, "492604" + documentedNodeFrameHex[6..], "hex"), out _) &&
           !OtaMessageCodec.TryParseAsyncNodeListResponse(
               CreateUserDataResponse(101, documentedStatusFrameHex, "hex"), out _) &&
           !OtaMessageCodec.TryParseAsyncNodeListResponse(
               CreateUserDataResponse(101, documentedNodeFrameHex + "00", "hex"), out _),
        "旧帧、错误 Header/设备类型、DataLen 不符和尾随字节必须拒绝。");
    var duplicateNodes = BuildNodeListFrame([((byte)5, (ushort)1, (byte)50, (byte)1), ((byte)5, (ushort)1, (byte)51, (byte)1)]);
    var zeroNode = BuildNodeListFrame([((byte)5, (ushort)0, (byte)50, (byte)1)]);
    var extenderAsNode = BuildNodeListFrame([((byte)FirmwareDeviceType.ExtenderS, (ushort)1, (byte)50, (byte)1)]);
    Assert(!OtaMessageCodec.TryParseAsyncNodeListResponse(CreateUserDataResponse(101, duplicateNodes, "hex"), out _) &&
           !OtaMessageCodec.TryParseAsyncNodeListResponse(CreateUserDataResponse(101, zeroNode, "hex"), out _) &&
           !OtaMessageCodec.TryParseAsyncNodeListResponse(CreateUserDataResponse(101, extenderAsNode, "hex"), out _),
        "同类型重复、零 Node ID 或将 Extender 类型作为 Node 必须拒绝。");
    var fiftyNodes = BuildNodeListFrame(Enumerable.Range(1, 50)
        .Select(value => ((byte)5, (ushort)value, value == 1 ? (byte)200 : (byte)50, (byte)1)));
    var fiftyOneNodes = BuildUserDataFrame(
        OtaMessageCodec.AsyncNodeListResponseCommand,
        [(byte)51, (byte)0, (byte)2, (byte)51]);
    Assert(OtaMessageCodec.TryParseAsyncNodeListResponse(CreateUserDataResponse(101, fiftyNodes, "hex"), out var boundary) &&
           boundary?.Nodes.Count == 50 && boundary.Nodes[0].Rssi == -200 &&
           !OtaMessageCodec.TryParseAsyncNodeListResponse(
               CreateUserDataResponse(101, fiftyOneNodes, "hex"), out _, out var capacitySource, out var capacityError) &&
           capacitySource == 101 && capacityError?.Contains("超过协议容量上限 50 项", StringComparison.Ordinal) == true,
        "Node 列表必须支持 50 项边界并拒绝 51 项容量溢出。");
    await using var mqtt = new FakeMqttTransport();
    var queryRequests = new ConcurrentDictionary<(uint ExtenderId, byte Command), int>();
    var activeForSameExtender = 0;
    var maxActiveForSameExtender = 0;
    var activeSync = new object();
    mqtt.OnPublished = async message =>
    {
        var payload = message.GetPayloadAsUtf8();
        var sequence = int.Parse(message.Topic.Split('/')[^1]);
        if (payload.Contains("\"query\":\"auth_list\"", StringComparison.Ordinal))
        {
            mqtt.Inject("ucchip/up/sgw/704027/auth-list",
                "{\"cmd\":3,\"auth_num\":1,\"101\":{\"detail\":\"online-a\",\"device_type\":2,\"software_version\":1}}");
            mqtt.Inject("ucchip/up/sgw/704027/auth-list",
                "{\"cmd\":3,\"auth_num\":5,\"101\":{\"detail\":\"online-a-duplicate\",\"device_type\":2,\"software_version\":1},\"202\":{\"detail\":\"online-b\",\"device_type\":2,\"software_version\":1},\"303\":{\"detail\":\"online-empty\",\"device_type\":2,\"software_version\":1},\"404\":{\"detail\":\"online-retry\",\"device_type\":2,\"software_version\":1},\"505\":{\"detail\":\"online-serial\",\"device_type\":2,\"software_version\":1}}");
            return;
        }
        if (payload.Contains("\"query\":\"base\"", StringComparison.Ordinal))
        {
            mqtt.Inject($"ucchip/up/sgw/704027/{sequence}",
                "{\"cmd\":3,\"ver\":\"v2.0\",\"src\":704027,\"base\":{\"dev_id\":704027,\"ota_software_version\":2,\"sw_ver\":\"v1.3.1\"}}");
            return;
        }
        if (!OtaMessageCodec.TryParseUserDataQuery(payload, out var extenderId, out var applicationCommand))
        {
            return;
        }
        var requestCount = queryRequests.AddOrUpdate((extenderId, applicationCommand), 1, (_, count) => count + 1);
        mqtt.Inject("ucchip/up/sgw/704027/ack",
            $"{{\"cmd\":100,\"src\":{extenderId},\"uc\":{{\"res\":\"success\"}}}}");

        if (extenderId == 505)
        {
            lock (activeSync)
            {
                activeForSameExtender++;
                maxActiveForSameExtender = Math.Max(maxActiveForSameExtender, activeForSameExtender);
            }
            await Task.Delay(20);
        }

        try
        {
            if (applicationCommand == OtaMessageCodec.AsyncStatusQueryCommand)
            {
                if (extenderId == 202)
                {
                    mqtt.Inject("ucchip/up/sgw/704027/wrong-source",
                        CreateUserDataResponse(999, BuildStatusFrame(1, 70, -5, 2, 1, 1), "hex"));
                    return;
                }
                var response = BuildStatusFrame(1, 70, -5, 2, 1, 2);
                mqtt.Inject("ucchip/up/sgw/704027/independent-sequence",
                    extenderId == 101
                        ? CreateUserDataResponse(extenderId, Convert.ToBase64String(Convert.FromHexString(response)), "base64")
                        : CreateUserDataResponse(extenderId, response, "hex"));
                if (extenderId == 101)
                {
                    mqtt.Inject("ucchip/up/sgw/704027/duplicate",
                        CreateUserDataResponse(extenderId, BuildStatusFrame(9, 99, -4, 9, 0, 0), "hex"));
                }
                return;
            }

            if (extenderId == 202)
            {
                return;
            }
            if (extenderId == 404 && requestCount == 1)
            {
                _ = Task.Run(async () =>
                {
                    await Task.Delay(70);
                    mqtt.Inject("ucchip/up/sgw/704027/late",
                        CreateUserDataResponse(
                            extenderId,
                            BuildNodeListFrame([((byte)5, (ushort)99, (byte)50, (byte)1)]),
                            "hex"));
                });
                return;
            }
            if (extenderId == 404)
            {
                mqtt.Inject("ucchip/up/sgw/704027/unrelated-sequence",
                    CreateUserDataResponse(
                        extenderId,
                        BuildNodeListFrame([((byte)6, (ushort)8, (byte)60, (byte)1)], 1, 2, 2),
                        "hex"));
                mqtt.Inject("ucchip/up/sgw/704027/unrelated-sequence",
                    CreateUserDataResponse(
                        extenderId,
                        BuildNodeListFrame([((byte)5, (ushort)8, (byte)61, (byte)1)], 0, 2, 2),
                        "hex"));
                return;
            }
            var nodes = extenderId switch
            {
                101 => BuildNodeListFrame([((byte)5, (ushort)20, (byte)58, (byte)1), ((byte)5, (ushort)10, (byte)0, (byte)23)]),
                303 => BuildNodeListFrame([]),
                505 => BuildNodeListFrame([((byte)5, (ushort)7, (byte)55, (byte)0)]),
                _ => BuildNodeListFrame([]),
            };
            mqtt.Inject("ucchip/up/sgw/704027/unrelated-sequence",
                CreateUserDataResponse(extenderId, nodes, "hex"));
        }
        finally
        {
            if (extenderId == 505)
            {
                lock (activeSync)
                {
                    activeForSameExtender--;
                }
            }
        }
    };

    var discovery = new DeviceDiscoveryService(
        mqtt,
        new DeviceDiscoveryOptions(
            TimeSpan.FromMilliseconds(60),
            TimeSpan.FromMilliseconds(10),
            2,
            TimeSpan.FromMilliseconds(30)));
    var discoveryPublishedCount = 0;
    discovery.MessagePublished += (_, _) => Interlocked.Increment(ref discoveryPublishedCount);
    var basicInfo = await discovery.QueryGatewayBasicInfoAsync("704027");
    Assert(basicInfo.GatewayId == 704027 && basicInfo.SoftwareVersion == 2,
        "Gateway 基础信息查询未正确关联响应或软件版本。");
    var extenders = await discovery.DiscoverExtendersAsync("704027");
    Assert(extenders.Select(item => item.ExtenderId).SequenceEqual([101U, 202U, 303U, 404U, 505U]),
        "Extender 分页聚合错误。");
    var statuses = await discovery.DiscoverExtenderStatusesAsync("704027", [101U, 202U]);
    Assert(statuses.Count == 2 &&
           statuses.Single(item => item.ExtenderId == 101).Status?.AsyncSoftwareVersion == 2 &&
           !statuses.Single(item => item.ExtenderId == 202).IsSuccess,
        "0x28 信息查询应按顶层 src 关联响应，并隔离单板超时。");
    var results = await discovery.DiscoverNodesAsync("704027", [101U, 202U, 303U, 404U]);
    Assert(results.Count == 4 && results[0].IsSuccess && results[0].ReportedCount == 2 &&
           results[0].Nodes.Count == 2 && results[0].Nodes[0].NodeId == 20 && results[0].Nodes[0].IsOnline &&
           results[0].Nodes[1].NodeId == 10 && !results[0].Nodes[1].IsOnline,
        "Node 查询应保留在线和离线项，并按在线在前、离线在后稳定排序。");
    Assert(!results[1].IsSuccess && results[0].Nodes.Count == 2,
        "单个 Extender 超时不应丢弃其他 Extender 结果。");
    Assert(results[2].IsSuccess && results[2].Nodes.Count == 0,
        "Node 空列表解析错误。");
    Assert(results[3].IsSuccess &&
           results[3].Nodes.Select(node => (node.NodeType, node.NodeId)).SequenceEqual([((byte)5, (ushort)8), ((byte)6, (ushort)8)]) &&
           queryRequests[(404, OtaMessageCodec.AsyncNodeListQueryCommand)] == 2,
        "Node 查询超时后应排空并重试；多页响应必须允许相同 ID、不同类型，并按 Node ID 和类型稳定排序。");

    var sameExtenderNodeTask = discovery.DiscoverNodesAsync("704027", [505U]);
    var sameExtenderStatusTask = discovery.DiscoverExtenderStatusesAsync("704027", [505U]);
    await Task.WhenAll(sameExtenderNodeTask, sameExtenderStatusTask);
    Assert(maxActiveForSameExtender == 1 &&
           sameExtenderNodeTask.Result.Single().Nodes.Single().SoftwareVersion == 0,
        "同一 Extender 的 0x18/0x27 必须严格串行，未知版本项仍应保留供 UI 禁用显示。");
    Assert(mqtt.Published
            .Select(message => JsonDocument.Parse(message.GetPayloadAsUtf8()).RootElement)
            .Where(root => root.TryGetProperty("cmd", out _))
            .All(root => root.GetProperty("cmd").GetInt32() is not (>= 10 and <= 13)),
        "MQTT 下行记录中不应再出现旧 cmd=10～13。");
    Assert(discoveryPublishedCount == mqtt.Published.Count,
        "设备发现服务的所有 MQTT 查询都必须触发 TX 记录事件。");

    await using var oldGatewayMqtt = new FakeMqttTransport();
    var oldGatewayDiscovery = new DeviceDiscoveryService(
        oldGatewayMqtt,
        new DeviceDiscoveryOptions(
            TimeSpan.FromMilliseconds(20),
            TimeSpan.FromMilliseconds(10),
            2,
            TimeSpan.FromMilliseconds(5)));
    var stopwatch = System.Diagnostics.Stopwatch.StartNew();
    var oldGatewayResults = await oldGatewayDiscovery.DiscoverNodesAsync(
        "704027",
        [101U, 202U, 303U, 404U]);
    stopwatch.Stop();
    Assert(oldGatewayResults.Count == 4 && oldGatewayResults.All(item => !item.IsSuccess),
        "不支持 cmd=100 的旧 Gateway 应返回分组失败结果，而不是伪造结果或抛出异常。");
    Assert(stopwatch.Elapsed < TimeSpan.FromMilliseconds(150),
        "旧 Gateway 不响应时应并行等待各 Extender，不能逐个累计超时。");
}

static string CreateUserDataResponse(uint extenderId, string encodedFrame, string format)
    => JsonSerializer.Serialize(new
    {
        cmd = OtaMessageCodec.UserDataCommand,
        ver = "v2.0",
        src = extenderId,
        dst = 0,
        fmt = format,
        data = encodedFrame,
    });

static string BuildNodeListFrame(
    IEnumerable<(byte Type, ushort Id, byte RssiAbsolute, byte Version)> nodes,
    byte pageIndex = 0,
    byte pageCount = 1,
    byte? totalCount = null)
{
    var items = nodes.ToArray();
    var data = new List<byte>(4 + items.Length * 5)
    {
        checked((byte)items.Length),
        pageIndex,
        pageCount,
        totalCount ?? checked((byte)items.Length),
    };
    foreach (var item in items)
    {
        data.Add(item.Type);
        data.Add((byte)(item.Id & 0xFF));
        data.Add((byte)(item.Id >> 8));
        data.Add(item.RssiAbsolute);
        data.Add(item.Version);
    }
    return BuildUserDataFrame(OtaMessageCodec.AsyncNodeListResponseCommand, data);
}

static string BuildStatusFrame(
    byte syncVersion,
    byte syncRssiAbsolute,
    sbyte syncSnr,
    byte asyncVersion,
    byte onlineCount,
    byte totalCount)
    => BuildUserDataFrame(
        OtaMessageCodec.AsyncStatusResponseCommand,
        [syncVersion, syncRssiAbsolute, unchecked((byte)syncSnr), asyncVersion, onlineCount, totalCount]);

static string BuildUserDataFrame(byte command, IReadOnlyList<byte> data)
{
    var header = 0x09 | command << 6 | (byte)FirmwareDeviceType.ExtenderA << 12;
    var frame = new byte[6 + data.Count];
    frame[0] = (byte)(header & 0xFF);
    frame[1] = (byte)((header >> 8) & 0xFF);
    frame[2] = (byte)((header >> 16) & 0xFF);
    frame[3] = 0x34;
    frame[4] = 0x12;
    frame[5] = unchecked((byte)data.Count);
    for (var index = 0; index < data.Count; index++) frame[6 + index] = data[index];
    return Convert.ToHexString(frame);
}

static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
{
    var deadline = DateTime.UtcNow + timeout;
    while (!condition())
    {
        if (DateTime.UtcNow >= deadline)
        {
            throw new TimeoutException("等待测试条件超时。");
        }
        await Task.Delay(5);
    }
}

static async Task VerifyEmbeddedBrokerAndMqttClientAsync()
{
    var port = GetFreeTcpPort();
    await using var broker = new EmbeddedMqttBroker();
    await broker.StartAsync(new EmbeddedMqttBrokerOptions(port));
    await using var subscriber = new Mqtt311Client();
    await using var publisher = new Mqtt311Client();
    var received = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
    var receivedCount = 0;
    subscriber.MessageReceived += (_, message) =>
    {
        Interlocked.Increment(ref receivedCount);
        received.TrySetResult(message.GetPayloadAsUtf8());
    };
    await subscriber.ConnectAsync(new MqttClientOptions("127.0.0.1", port, "smoke-subscriber"));
    await publisher.ConnectAsync(new MqttClientOptions("127.0.0.1", port, "smoke-publisher"));
    await subscriber.SubscribeAsync("smoke/ota");
    await Task.Delay(25);
    await publisher.PublishAsync(new MqttApplicationMessage("smoke/ota", Encoding.UTF8.GetBytes("ok"), QualityOfService: 1));
    Assert(await received.Task.WaitAsync(TimeSpan.FromSeconds(3)) == "ok", "MQTT 发布/订阅失败。");
    await subscriber.UnsubscribeAsync("smoke/ota");
    await Task.Delay(25);
    await publisher.PublishAsync(new MqttApplicationMessage("smoke/ota", Encoding.UTF8.GetBytes("ignored"), QualityOfService: 1));
    await Task.Delay(100);
    Assert(Volatile.Read(ref receivedCount) == 1, "MQTT 取消订阅后不应继续收到旧主题消息。");
}

static async Task VerifyMqttReconnectLifecycleAsync()
{
    var first = new LifecycleMqttTransport();
    var failedReplacement = new LifecycleMqttTransport(failConnect: true);
    var recovered = new LifecycleMqttTransport();
    var transports = new Queue<LifecycleMqttTransport>([first, failedReplacement, recovered]);
    await using var reconnecting = new ReconnectingMqttTransport(() => transports.Dequeue());
    var options = new MqttClientOptions("127.0.0.1", 1883, "reconnect-lifecycle");

    await reconnecting.ConnectAsync(options);
    first.ForceDisconnected();
    var replacementFailed = false;
    try
    {
        await reconnecting.ConnectAsync(options);
    }
    catch (InvalidOperationException exception) when (exception.Message == "模拟连接失败")
    {
        replacementFailed = true;
    }
    Assert(replacementFailed && first.DisposeCount == 1 && failedReplacement.DisposeCount == 1,
        "MQTT 替换连接失败时必须释放旧连接和失败的新连接各一次。");

    await reconnecting.ConnectAsync(options);
    Assert(reconnecting.IsConnected && recovered.IsConnected,
        "MQTT 替换连接失败后必须能够再次连接，不能复用已释放客户端。");

    var mqttClient = new Mqtt311Client();
    await mqttClient.DisposeAsync();
    await mqttClient.DisposeAsync();
}

static async Task VerifyReportsAsync(string workspace)
{
    var finalResult = new GatewayFinalResult(1, 1, 2, "Sync", "升级完成", true);
    var report = new OtaReport
    {
        Task = new OtaTask
        {
            Mode = OtaMode.Traditional,
            DeviceType = DeviceType.Sync,
            Target = OtaTaskTarget.Broadcast(),
            OldVersion = "1",
            NewVersion = "2",
        },
        FinalState = OtaTaskState.Succeeded,
    };
    report.AddUpdate(new OtaExecutionUpdate(
        report.Task.Id,
        OtaTaskState.Succeeded,
        "Gateway 最终结果上报：升级完成。",
        DateTimeOffset.Now,
        FinalResult: finalResult));
    var jsonPath = await OtaReportExporter.ExportJsonAsync(report, Path.Combine(workspace, "report.json"));
    var htmlPath = await OtaReportExporter.ExportHtmlAsync(report, Path.Combine(workspace, "report.html"));
    Assert(File.Exists(jsonPath) && File.Exists(htmlPath), "报告导出失败。");
    Assert((await File.ReadAllTextAsync(htmlPath)).Contains("日志解析不支持", StringComparison.Ordinal), "传统模式报告应标记日志解析不支持。");
    var databasePath = Path.Combine(workspace, "reports.db");
    var store = new SqliteReportStore(databasePath);
    await store.SaveAsync(report);
    Assert((await store.LoadRecentAsync()).Single().Id == report.Id, "SQLite 报告存储失败。");
    var otherModeReport = new OtaReport
    {
        Task = new OtaTask { Mode = OtaMode.IPM, DeviceType = DeviceType.Mcu },
        StartedAt = report.StartedAt.AddMinutes(1),
    };
    await store.SaveAsync(otherModeReport);
    Assert((await store.LoadRecentAsync(1, mode: OtaMode.Traditional)).Single().Id == report.Id &&
        (await store.LoadRecentAsync(1, mode: OtaMode.IPM)).Single().Id == otherModeReport.Id,
        "单任务报告必须在排序截断前按模式查询。");
    await store.DeleteAsync(otherModeReport.Id);
    await using (var connection = new SqliteConnection($"Data Source={databasePath};Pooling=False"))
    {
        await connection.OpenAsync();
        await using var read = connection.CreateCommand();
        read.CommandText = "SELECT json FROM ota_reports WHERE id = $id;";
        read.Parameters.AddWithValue("$id", report.Id.ToString());
        var json = (string)(await read.ExecuteScalarAsync())!;
        var legacyJson = json
            .Replace("\"OldVersion\":1", "\"OldVersion\":\"1\"", StringComparison.Ordinal)
            .Replace("\"NewVersion\":2", "\"NewVersion\":\"2\"", StringComparison.Ordinal);
        await using var update = connection.CreateCommand();
        update.CommandText = "UPDATE ota_reports SET json = $json WHERE id = $id;";
        update.Parameters.AddWithValue("$json", legacyJson);
        update.Parameters.AddWithValue("$id", report.Id.ToString());
        await update.ExecuteNonQueryAsync();
    }
    var migratedReport = (await store.LoadRecentAsync()).Single();
    Assert(
        migratedReport.Timeline.Single().FinalResult is { OldVersion: 1, NewVersion: 2 },
        "SQLite 报告应兼容旧版本中以字符串保存的数值字段。");
    report.ArchivedAt = DateTimeOffset.Now;
    await store.SaveAsync(report);
    Assert((await store.LoadRecentAsync()).Single().IsArchived, "SQLite 报告归档状态未持久化。");
    await store.DeleteAsync(report.Id);
    Assert((await store.LoadRecentAsync()).Count == 0, "SQLite 报告删除失败。");

    var plan = CreateSmokeTestPlan(continueOnFailure: false, interItemDelaySeconds: 0);
    var planReport = new OtaTestPlanReport
    {
        Plan = plan,
        FinalState = OtaTestPlanState.Failed,
        FinishedAt = DateTimeOffset.Now,
        Items =
        [
            new OtaTestPlanItemReport
            {
                Template = plan.Items[0],
                State = OtaTestPlanItemState.Succeeded,
                ResolvedTargets = ["1821373/53936"],
                ChildReportIds = [Guid.NewGuid()],
                Message = "版本复查通过。",
            },
            new OtaTestPlanItemReport
            {
                Template = plan.Items[1],
                State = OtaTestPlanItemState.Failed,
                Message = "模拟失败。",
            },
            new OtaTestPlanItemReport
            {
                Template = plan.Items[2],
                State = OtaTestPlanItemState.Skipped,
                Message = "前序任务未通过。",
            },
        ],
    };
    var planJsonPath = await OtaTestPlanReportExporter.ExportJsonAsync(planReport, Path.Combine(workspace, "plan-report.json"));
    var planHtmlPath = await OtaTestPlanReportExporter.ExportHtmlAsync(planReport, Path.Combine(workspace, "plan-report.html"));
    await store.SavePlanAsync(planReport);
    var loadedPlan = (await store.LoadRecentPlansAsync()).Single();
    var otherModePlan = new OtaTestPlanReport
    {
        Plan = new OtaTestPlanTemplate { Mode = OtaMode.IPM },
        StartedAt = planReport.StartedAt.AddMinutes(1),
    };
    await store.SavePlanAsync(otherModePlan);
    Assert((await store.LoadRecentPlansAsync(1, mode: plan.Mode)).Single().Id == planReport.Id &&
        (await store.LoadRecentPlansAsync(1, mode: OtaMode.IPM)).Single().Id == otherModePlan.Id,
        "测试计划报告必须在排序截断前按模式查询。");
    await store.DeletePlanAsync(otherModePlan.Id);
    Assert(File.Exists(planJsonPath) && File.Exists(planHtmlPath) && loadedPlan.Id == planReport.Id &&
           loadedPlan.Items[0].ResolvedTargets.SequenceEqual(["1821373/53936"]) &&
           loadedPlan.Items[0].ChildReportIds.Count == 1,
        "测试计划汇总报告导出、SQLite 存储或子报告关联失败。 ");
    planReport.ArchivedAt = DateTimeOffset.Now;
    await store.SavePlanAsync(planReport);
    Assert((await store.LoadRecentPlansAsync()).Single().IsArchived, "测试计划报告归档状态未持久化。 ");
    await store.DeletePlanAsync(planReport.Id);
    Assert((await store.LoadRecentPlansAsync()).Count == 0, "测试计划报告删除失败。 ");
    Assert(await store.NextAsync() == 1 && await store.NextAsync() == 2, "SQLite 任务序号递增错误。");
}

static async Task VerifyCycleRunnerAsync(string workspace)
{
    var patch = Path.Combine(workspace, "cycle.patch");
    await File.WriteAllBytesAsync(patch, [1, 2, 3]);
    var forward = new OtaTask { Mode = OtaMode.Traditional, DeviceType = DeviceType.Gateway, OldVersion = "1", NewVersion = "2", PatchPath = patch };
    var reverse = new OtaTask { Mode = OtaMode.Traditional, DeviceType = DeviceType.Gateway, OldVersion = "2", NewVersion = "1", PatchPath = patch };
    var launcher = new StaticTaskLauncher(OtaTaskState.Succeeded);
    var fixedDelays = new List<TimeSpan>();
    var fixedRunner = new OtaCycleRunner((delay, _) =>
    {
        fixedDelays.Add(delay);
        return Task.CompletedTask;
    });
    var result = await fixedRunner.RunAsync(
        new OtaCycleDefinition(
            forward,
            reverse,
            2,
            new OtaCycleIntervalOptions(OtaCycleIntervalMode.Fixed, FixedSeconds: 3)),
        launcher);
    Assert(result.State == OtaTaskState.Succeeded && launcher.CallCount == 4, "双向循环升级未按预期执行。 ");
    Assert(fixedDelays.Count == 3 && fixedDelays.All(delay => delay == TimeSpan.FromSeconds(3)),
        "固定循环间隔应只出现在相邻单次升级之间。");

    var invalidLauncher = new StaticTaskLauncher(OtaTaskState.Succeeded);
    var invalidResult = await fixedRunner.RunAsync(new OtaCycleDefinition(forward, forward, 1), invalidLauncher);
    Assert(invalidResult.State == OtaTaskState.Failed && invalidLauncher.CallCount == 0,
        "传统循环任务仍应拒绝不匹配的版本方向。");
    var syncForward = new OtaTask { Mode = OtaMode.IPM, DeviceType = DeviceType.Sync, PackageKind = PackageKind.Patch, OldVersion = "0", NewVersion = "2" };
    var syncReverse = new OtaTask { Mode = OtaMode.IPM, DeviceType = DeviceType.Sync, PackageKind = PackageKind.Patch, OldVersion = "0", NewVersion = "1" };
    var invalidSync = await fixedRunner.RunAsync(new OtaCycleDefinition(syncForward, syncReverse, 1), invalidLauncher);
    Assert(invalidSync.State == OtaTaskState.Failed && invalidLauncher.CallCount == 0,
        "IPM 同步差分仍需严格匹配正反向版本。");

    var randomDelays = new List<TimeSpan>();
    var randomRunner = new OtaCycleRunner((delay, _) =>
    {
        randomDelays.Add(delay);
        return Task.CompletedTask;
    }, new Random(20260820));
    await randomRunner.RunAsync(
        new OtaCycleDefinition(
            forward,
            reverse,
            2,
            new OtaCycleIntervalOptions(OtaCycleIntervalMode.Random, RandomMinimumSeconds: 2, RandomMaximumSeconds: 5)),
        new StaticTaskLauncher(OtaTaskState.Succeeded));
    Assert(randomDelays.Count == 3 && randomDelays.All(delay => delay >= TimeSpan.FromSeconds(2) && delay <= TimeSpan.FromSeconds(5)),
        "随机循环间隔必须落在用户配置的闭区间内。");

    var zeroDelayCalls = 0;
    var zeroRunner = new OtaCycleRunner((_, _) =>
    {
        zeroDelayCalls++;
        return Task.CompletedTask;
    });
    await zeroRunner.RunAsync(
        new OtaCycleDefinition(
            forward,
            reverse,
            1,
            new OtaCycleIntervalOptions(OtaCycleIntervalMode.Fixed, FixedSeconds: 0)),
        new StaticTaskLauncher(OtaTaskState.Succeeded));
    Assert(zeroDelayCalls == 0, "循环间隔为 0 秒时必须保持原有连续执行逻辑。");

    var failedRunner = new OtaCycleRunner();
    var failedResult = await failedRunner.RunAsync(
        new OtaCycleDefinition(forward, reverse, 100),
        new SequenceTaskLauncher(
            OtaTaskState.Succeeded,
            OtaTaskState.Succeeded,
            OtaTaskState.Succeeded,
            OtaTaskState.Failed));
    Assert(
        failedResult.State == OtaTaskState.Failed
        && failedResult.Message.Contains("循环第 2/100 轮 · 反向失败", StringComparison.Ordinal),
        "循环升级失败结果必须明确标出失败轮次、总轮数和方向。");

    var waitStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    var cancellableRunner = new OtaCycleRunner(async (_, cancellationToken) =>
    {
        waitStarted.TrySetResult(true);
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
    });
    using var cancellation = new CancellationTokenSource();
    var cancellableRun = cancellableRunner.RunAsync(
        new OtaCycleDefinition(
            forward,
            reverse,
            1,
            new OtaCycleIntervalOptions(OtaCycleIntervalMode.Fixed, FixedSeconds: 10)),
        new StaticTaskLauncher(OtaTaskState.Succeeded),
        cancellation.Token);
    await waitStarted.Task;
    cancellation.Cancel();
    try
    {
        await cancellableRun;
        Assert(false, "循环升级间隔等待应支持取消。");
    }
    catch (OperationCanceledException)
    {
    }
}

static async Task VerifyTestPlanRunnerAsync(string workspace)
{
    var plan = CreateSmokeTestPlan(continueOnFailure: false, interItemDelaySeconds: 2);
    var delays = new List<TimeSpan>();
    var executor = new ScriptedTestPlanExecutor();
    var updates = new List<OtaTestPlanItemUpdate>();
    var runner = new OtaTestPlanRunner((delay, _) =>
    {
        delays.Add(delay);
        return Task.CompletedTask;
    });
    runner.Updated += (_, update) => updates.Add(update);
    var result = await runner.RunAsync(plan, executor);
    Assert(result.State == OtaTestPlanState.Succeeded && result.Succeeded == 3,
        "测试计划全部成功时总结果错误。 ");
    Assert(executor.ExecutionOrder.SequenceEqual(plan.Items.OrderBy(item => item.Order).Select(item => item.Id)) &&
           executor.MaximumConcurrentExecutions == 1,
        "测试计划必须严格按顺序串行执行，不能重叠。 ");
    Assert(executor.VerifyCallCount == 3 && delays.SequenceEqual([TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2)]),
        "测试计划应在每项结束后执行版本复查，并只在相邻任务之间等待。 ");
    Assert(updates.Count(update => update.State == OtaTestPlanItemState.Succeeded) == 3 &&
           updates.Count(update => update.State == OtaTestPlanItemState.Verifying) == 3,
        "测试计划任务状态流缺少版本复查或成功终态。 ");

    var failFastExecutor = new ScriptedTestPlanExecutor(
        [OtaTaskState.Succeeded, OtaTaskState.Failed, OtaTaskState.Succeeded]);
    var failFastUpdates = new List<OtaTestPlanItemUpdate>();
    var failFastRunner = new OtaTestPlanRunner();
    failFastRunner.Updated += (_, update) => failFastUpdates.Add(update);
    var failFast = await failFastRunner.RunAsync(plan, failFastExecutor);
    Assert(failFast.State == OtaTestPlanState.Failed && failFastExecutor.ExecutionOrder.Count == 2 && failFast.Skipped == 1 &&
           failFastUpdates.Any(update => update.ItemId == plan.Items[2].Id && update.State == OtaTestPlanItemState.Skipped),
        "默认遇错停止时应跳过全部后续任务。 ");

    var continuePlan = plan with { ContinueOnFailure = true, InterItemDelaySeconds = 0 };
    var continueExecutor = new ScriptedTestPlanExecutor(
        [OtaTaskState.Succeeded, OtaTaskState.Failed, OtaTaskState.Succeeded]);
    var continueResult = await new OtaTestPlanRunner().RunAsync(continuePlan, continueExecutor);
    Assert(continueResult.State == OtaTestPlanState.Failed &&
           continueResult.Succeeded == 2 && continueResult.Failed == 1 && continueExecutor.ExecutionOrder.Count == 3,
        "失败后继续策略应执行剩余任务，但计划总结果仍为失败。 ");

    var preflightExecutor = new ScriptedTestPlanExecutor { PreflightFailureItemId = plan.Items[1].Id };
    var preflightResult = await new OtaTestPlanRunner().RunAsync(plan, preflightExecutor);
    Assert(preflightResult.State == OtaTestPlanState.Failed && preflightExecutor.ExecutionOrder.Count == 0,
        "全量预检存在失败项时不应启动任何升级任务。 ");

    var cancellationExecutor = new ScriptedTestPlanExecutor { BlockExecution = true };
    var cancellationUpdates = new List<OtaTestPlanItemUpdate>();
    var cancellationRunner = new OtaTestPlanRunner();
    cancellationRunner.Updated += (_, update) => cancellationUpdates.Add(update);
    var running = cancellationRunner.RunAsync(plan with { InterItemDelaySeconds = 0 }, cancellationExecutor);
    await cancellationExecutor.ExecutionStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
    await cancellationRunner.CancelAsync();
    var cancelled = await running;
    Assert(cancelled.State == OtaTestPlanState.Cancelled && cancellationExecutor.CancelCallCount == 1 &&
           cancellationUpdates.Any(update => update.State == OtaTestPlanItemState.Cancelled) &&
           cancellationUpdates.Count(update => update.State == OtaTestPlanItemState.Skipped) == 2,
        "取消计划时应取消当前项并跳过未执行项。 ");
}

static void VerifyTestPlanVersionProjection()
{
    var patch = new OtaTestPlanPatchReference { FilePath = "gateway.bin" };
    var forward = new OtaTestPlanItemTemplate
    {
        Name = "网关正向 0.1 to 0.2",
        Order = 1,
        Mode = OtaMode.EcoLink,
        GatewayId = "704027",
        DeviceType = DeviceType.Gateway,
        ExecutionKind = OtaTestPlanExecutionKind.Forward,
        OldVersion = "1",
        NewVersion = "2",
        ForwardPatch = patch,
        TargetRule = new OtaTestPlanTargetRule { ResolutionMode = OtaTargetResolutionMode.DynamicMatch },
    };
    var reverse = forward with
    {
        Id = Guid.NewGuid(),
        Name = "网关反向 0.2 to 0.1",
        Order = 2,
        ExecutionKind = OtaTestPlanExecutionKind.Reverse,
        OldVersion = "2",
        NewVersion = "1",
    };
    var cycle = forward with
    {
        Id = Guid.NewGuid(),
        Name = "网关循环 0.1 to 0.2",
        ExecutionKind = OtaTestPlanExecutionKind.Cycle,
    };
    Assert(OtaTestPlanVersionProjection.FindPreviousCompatible([forward], reverse)?.Id == forward.Id &&
           OtaTestPlanVersionProjection.GetProjectedEndVersion(forward) == 2 &&
           OtaTestPlanVersionProjection.GetProjectedEndVersion(reverse) == 1 &&
           OtaTestPlanVersionProjection.GetProjectedEndVersion(cycle) == 1,
        "串行计划应以前序兼容任务的预计结束版本校验后续任务，循环任务应回到起始版本。 ");

    var differentGateway = reverse with { Id = Guid.NewGuid(), GatewayId = "704028" };
    Assert(OtaTestPlanVersionProjection.FindPreviousCompatible([forward], differentGateway) is null,
        "不同 Gateway 的任务不能共享版本推演状态。 ");
}

static OtaTestPlanTemplate CreateSmokeTestPlan(bool continueOnFailure, int interItemDelaySeconds)
{
    var patch = new OtaTestPlanPatchReference
    {
        FilePath = "D:\\smoke\\plan.patch",
        Md5 = "d41d8cd98f00b204e9800998ecf8427e",
        Sha256 = new string('0', 64),
    };
    var items = new[] { DeviceType.Node, DeviceType.Async, DeviceType.Sync }
        .Select((deviceType, index) => new OtaTestPlanItemTemplate
        {
            Name = $"计划任务 {index + 1}",
            Order = index + 1,
            Mode = OtaMode.EcoLink,
            GatewayId = "704027",
            DeviceType = deviceType,
            ExecutionKind = OtaTestPlanExecutionKind.Forward,
            OldVersion = "1",
            NewVersion = "2",
            ForwardPatch = patch,
            NodeRetryCount = deviceType == DeviceType.Node ? 1 : 0,
            TargetRule = new OtaTestPlanTargetRule
            {
                ResolutionMode = OtaTargetResolutionMode.FixedIds,
                DeviceIds = ["1821373"],
                ExtenderTargets = deviceType == DeviceType.Node
                    ? [new OtaExtenderTarget("1821373", ["53936"])]
                    : [],
                NodeType = deviceType == DeviceType.Node ? 5 : null,
            },
        }).ToArray();
    return new OtaTestPlanTemplate
    {
        Name = "Node 到 Async 串行计划",
        Mode = OtaMode.EcoLink,
        GatewayId = "704027",
        ContinueOnFailure = continueOnFailure,
        InterItemDelaySeconds = interItemDelaySeconds,
        Items = items,
    };
}

static async Task VerifyDiffManifestGateAsync(string workspace)
{
    var oldPath = Path.Combine(workspace, "old.bin");
    var newPath = Path.Combine(workspace, "new.bin");
    var samePath = Path.Combine(workspace, "same.bin");
    var patchPath = Path.Combine(workspace, "diff.patch");
    var oldImage = CreateFirmwareImage(FirmwareDeviceType.Socket, 1, 0x11);
    var newImage = CreateFirmwareImage(FirmwareDeviceType.Socket, 2, 0x22);
    await File.WriteAllBytesAsync(oldPath, oldImage);
    await File.WriteAllBytesAsync(newPath, newImage);
    await File.WriteAllBytesAsync(samePath, oldImage);
    await File.WriteAllBytesAsync(patchPath, [7, 8]);
    Assert(await FirmwareImageHash.AreIdenticalAsync(oldPath, samePath), "相同镜像哈希校验失败。");
    Assert(!await FirmwareImageHash.AreIdenticalAsync(oldPath, newPath), "不同镜像被误判为相同。");
    var request = new DiffRequest(oldPath, newPath, patchPath, DeviceType.Node, "1", "2");
    var engine = new UnavailableDiffEngine();
    Assert(!((await engine.GenerateAsync(request)).IsSuccess), "未认证差分引擎不得生成 Patch。");
    var manifest = await PackageManifestFactory.CreateAsync(engine.GetInfo(), request, await PatchMetadata.FromFileAsync(patchPath), false);
    var output = await PackageManifestExporter.ExportAsync(manifest, patchPath + ".json");
    var oldIdentity = await FirmwareIdentityReader.ReadAsync(oldPath);
    var newIdentity = await FirmwareIdentityReader.ReadAsync(newPath);
    Assert((byte)FirmwareDeviceType.Server == 0 && (byte)FirmwareDeviceType.Gateway == 1 &&
        (byte)FirmwareDeviceType.ExtenderA == 2 && (byte)FirmwareDeviceType.ExtenderS == 3 &&
        (byte)FirmwareDeviceType.RoomLight == 4 && (byte)FirmwareDeviceType.Switch == 5 &&
        (byte)FirmwareDeviceType.Socket == 6 && (byte)FirmwareDeviceType.Slc == 7 &&
        (byte)FirmwareDeviceType.Dtu == 8 && (byte)FirmwareDeviceType.LowPowerDtu == 9,
        "v2.0 固件设备类型值与协议定义不一致。");
    foreach (var (code, expectedType) in new[]
    {
        (1, DeviceType.Gateway), (2, DeviceType.Async), (3, DeviceType.Sync),
        (4, DeviceType.Node), (5, DeviceType.Node), (6, DeviceType.Node),
        (7, DeviceType.Node), (8, DeviceType.Node), (9, DeviceType.Node),
    })
    {
        var typedImagePath = Path.Combine(workspace, $"device-type-{code}.bin");
        await File.WriteAllBytesAsync(typedImagePath, CreateFirmwareImage((FirmwareDeviceType)code, 2, 0x22));
        var typedIdentity = await FirmwareIdentityReader.ReadAsync(typedImagePath);
        Assert(typedIdentity.DeviceTypeCode == code && typedIdentity.OtaDeviceType == expectedType,
            $"设备类型 {code} 的镜像解析或 OTA 路由错误。");
    }
    Assert(oldIdentity.DeviceType == FirmwareDeviceType.Socket && oldIdentity.Version == 1
        && oldIdentity.SuggestedPatchNameTo(newIdentity) == "socket-v1-to-v2.patch"
        && FirmwarePatchNaming.CreateName(oldIdentity.PatchPrefix, 1, 2, "jp01")
            == "socket-v1-to-v2-jp01.patch"
        && FirmwarePatchNaming.IsValidUserSuffix("tester01")
        && FirmwarePatchNaming.IsValidUserSuffix("A123456789012345")
        && !FirmwarePatchNaming.IsValidUserSuffix("A1234567890123456")
        && !FirmwarePatchNaming.IsValidUserSuffix("中文")
        && manifest.PatchType == "socket" && manifest.SchemaVersion == 2,
        "固件身份识别或 Patch 自动命名错误。");
    var expectedNodePrefixes = new Dictionary<FirmwareDeviceType, string>
    {
        [FirmwareDeviceType.RoomLight] = "room-light",
        [FirmwareDeviceType.Switch] = "switch",
        [FirmwareDeviceType.Socket] = "socket",
        [FirmwareDeviceType.Dtu] = "dtu",
        [FirmwareDeviceType.Slc] = "street-light",
        [FirmwareDeviceType.LowPowerDtu] = "low-power-dtu",
    };
    Assert(expectedNodePrefixes.All(item => FirmwarePatchNaming.GetPrefix(item.Key) == item.Value),
        "不同 Node 类型必须使用互不覆盖的 Patch 文件名前缀。");
    var legacyManifest = manifest with { PatchType = "node", PatchVerified = true };
    await PackageManifestExporter.ExportAsync(legacyManifest, patchPath + ".json");
    try
    {
        await PackageManifestImporter.LoadAndValidateAsync(patchPath);
        throw new InvalidOperationException("旧 node 前缀在类型重排后不能再安全映射到 v2 设备。");
    }
    catch (InvalidDataException) { }
    await PackageManifestExporter.ExportAsync(manifest with { SchemaVersion = 1, PatchVerified = true }, patchPath + ".json");
    try
    {
        await PackageManifestImporter.LoadAndValidateAsync(patchPath);
        throw new InvalidOperationException("旧类型编号的 v1 清单不能按 v2 类型表导入。");
    }
    catch (InvalidDataException) { }
    Assert(File.Exists(output) && !manifest.PatchVerified, "Manifest 导出或 PatchTest 门禁错误。");
}

static async Task VerifyNativePatchVerifierAsync(string workspace)
{
    var testRoot = Path.Combine(workspace, "native-patch-verifier");
    Directory.CreateDirectory(testRoot);
    var oldPath = Path.Combine(testRoot, "old.bin");
    var newPath = Path.Combine(testRoot, "new.bin");
    var patchPath = Path.Combine(testRoot, "valid.patch");
    var corruptedPatchPath = Path.Combine(testRoot, "corrupted.patch");
    var truncatedPatchPath = Path.Combine(testRoot, "truncated.patch");
    var oldImage = CreatePartitionedFirmwareImage(version: 1, changed: false);
    var newImage = CreatePartitionedFirmwareImage(version: 2, changed: true);
    await File.WriteAllBytesAsync(oldPath, oldImage);
    await File.WriteAllBytesAsync(newPath, newImage);

    var engine = new NativeBsdiffEngine();
    Assert(engine.GetInfo().StatusMessage.Contains("原生还原验证器已就绪", StringComparison.Ordinal),
        "原生 Patch 验证器未被差分引擎识别。 ");
    var generation = await engine.GenerateAsync(
        new DiffRequest(oldPath, newPath, patchPath, DeviceType.Node, "1", "2"));
    Assert(generation.IsSuccess && File.Exists(patchPath) && new FileInfo(patchPath).Length > 0,
        $"原生验证器测试 Patch 制作失败：{generation.Message}");

    var verification = await engine.VerifyAsync(oldPath, patchPath, newPath);
    Assert(verification.IsSuccess,
        $"原生 Patch 还原验证失败：{verification.Message}");

    var corruptedPatch = await File.ReadAllBytesAsync(patchPath);
    corruptedPatch[^1] ^= 0x5A;
    await File.WriteAllBytesAsync(corruptedPatchPath, corruptedPatch);
    Assert(!(await engine.VerifyAsync(oldPath, corruptedPatchPath, newPath)).IsSuccess,
        "原生验证器必须拒绝内容损坏的 Patch。 ");

    await File.WriteAllBytesAsync(truncatedPatchPath, corruptedPatch.AsSpan(0, 15).ToArray());
    Assert(!(await engine.VerifyAsync(oldPath, truncatedPatchPath, newPath)).IsSuccess,
        "原生验证器必须拒绝截断的 Patch。 ");
}

static byte[] CreatePartitionedFirmwareImage(byte version, bool changed)
{
    const int secondPartitionLength = 8 * 1024;
    const int thirdPartitionLength = 8 * 1024;
    const int fourthPartitionLength = 16 * 1024;
    var image = Enumerable.Repeat(
        (byte)0x11,
        FirmwareIdentityReader.BootloaderLength
        + secondPartitionLength
        + thirdPartitionLength
        + fourthPartitionLength).ToArray();

    if (changed)
    {
        for (var index = FirmwareIdentityReader.BootloaderLength; index < image.Length; index += 97)
        {
            image[index] = (byte)((index / 97) & 0xFF);
        }
        for (var index = FirmwareIdentityReader.BootloaderLength + secondPartitionLength;
             index < image.Length;
             index += 211)
        {
            image[index] ^= 0xA5;
        }
    }

    image[FirmwareIdentityReader.IdentityOffset] = version;
    image[FirmwareIdentityReader.EcoMagicOffset] = (byte)'e';
    image[FirmwareIdentityReader.EcoMagicOffset + 1] = (byte)'c';
    image[FirmwareIdentityReader.EcoMagicOffset + 2] = (byte)'o';
    image[FirmwareIdentityReader.EcoMagicOffset + 3] = (byte)FirmwareDeviceType.Socket;

    var tableOffset = FirmwareIdentityReader.BootloaderLength - 128;
    image[tableOffset] = (byte)'U';
    image[tableOffset + 1] = (byte)'C';
    image[tableOffset + 2] = 4;
    image[tableOffset + 3] = (byte)'F';
    BitConverter.TryWriteBytes(image.AsSpan(tableOffset + 4, 4), FirmwareIdentityReader.BootloaderLength);
    BitConverter.TryWriteBytes(image.AsSpan(tableOffset + 8, 4), secondPartitionLength);
    BitConverter.TryWriteBytes(image.AsSpan(tableOffset + 12, 4), thirdPartitionLength);
    BitConverter.TryWriteBytes(image.AsSpan(tableOffset + 16, 4), fourthPartitionLength);
    return image;
}

static byte[] CreateFirmwareImage(FirmwareDeviceType deviceType, byte version, byte fill)
{
    var image = Enumerable.Repeat(fill, 28 * 1024).Select(value => (byte)value).ToArray();
    image[FirmwareIdentityReader.IdentityOffset] = version;
    image[FirmwareIdentityReader.EcoMagicOffset] = (byte)'e';
    image[FirmwareIdentityReader.EcoMagicOffset + 1] = (byte)'c';
    image[FirmwareIdentityReader.EcoMagicOffset + 2] = (byte)'o';
    image[FirmwareIdentityReader.EcoMagicOffset + 3] = (byte)deviceType;
    return image;
}

static int GetFreeTcpPort()
{
    var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    var port = ((IPEndPoint)listener.LocalEndpoint).Port;
    listener.Stop();
    return port;
}

static void Assert(bool condition, string message)
{
    if (!condition)
    {
        throw new InvalidOperationException(message);
    }
}

sealed class TransientPatchHttpHandler(byte[] payload) : HttpMessageHandler
{
    private int _headAttempts;
    private int _fullGetAttempts;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.Method == HttpMethod.Head && Interlocked.Increment(ref _headAttempts) == 1)
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        }

        if (request.Method == HttpMethod.Head)
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent([]),
            };
            response.Content.Headers.ContentLength = payload.Length;
            return Task.FromResult(response);
        }

        if (request.Headers.Range is not null)
        {
            var response = new HttpResponseMessage(HttpStatusCode.PartialContent)
            {
                Content = new ByteArrayContent(payload[..1]),
            };
            response.Content.Headers.ContentRange = new ContentRangeHeaderValue(0, 0, payload.Length);
            return Task.FromResult(response);
        }

        if (Interlocked.Increment(ref _fullGetAttempts) == 1)
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new FailingHttpContent(payload.Length),
            });
        }

        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(payload),
        });
    }
}

sealed class FailingHttpContent(long length) : HttpContent
{
    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        => Task.FromException(new IOException("模拟 HTTP 响应正文提前结束。"));

    protected override bool TryComputeLength(out long computedLength)
    {
        computedLength = length;
        return true;
    }
}

sealed class FakeMqttTransport : IMqttTransport
{
    public bool IsConnected { get; private set; } = true;

    public List<MqttApplicationMessage> Published { get; } = [];

    public List<string> Subscriptions { get; } = [];

    public List<string> Unsubscriptions { get; } = [];

    public Func<MqttApplicationMessage, Task>? OnPublished { get; set; }

    public event EventHandler<MqttApplicationMessage>? MessageReceived;

    public Task ConnectAsync(MqttClientOptions options, CancellationToken cancellationToken = default)
    {
        IsConnected = true;
        return Task.CompletedTask;
    }

    public Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        IsConnected = false;
        return Task.CompletedTask;
    }

    public Task SubscribeAsync(string topicFilter, byte qualityOfService = 1, CancellationToken cancellationToken = default)
    {
        Subscriptions.Add(topicFilter);
        return Task.CompletedTask;
    }

    public Task UnsubscribeAsync(string topicFilter, CancellationToken cancellationToken = default)
    {
        Unsubscriptions.Add(topicFilter);
        return Task.CompletedTask;
    }

    public async Task PublishAsync(MqttApplicationMessage message, CancellationToken cancellationToken = default)
    {
        lock (Published)
        {
            Published.Add(message);
        }
        if (OnPublished is not null) await OnPublished(message);
    }

    public void Inject(string topic, string payload) => MessageReceived?.Invoke(this, new MqttApplicationMessage(topic, Encoding.UTF8.GetBytes(payload)));

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

sealed class LifecycleMqttTransport(bool failConnect = false) : IMqttTransport
{
    public bool IsConnected { get; private set; }

    public int DisposeCount { get; private set; }

    public event EventHandler<MqttApplicationMessage>? MessageReceived
    {
        add { }
        remove { }
    }

    public Task ConnectAsync(MqttClientOptions options, CancellationToken cancellationToken = default)
    {
        if (DisposeCount > 0) throw new ObjectDisposedException(nameof(LifecycleMqttTransport));
        if (failConnect) throw new InvalidOperationException("模拟连接失败");
        IsConnected = true;
        return Task.CompletedTask;
    }

    public Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        IsConnected = false;
        return Task.CompletedTask;
    }

    public Task SubscribeAsync(string topicFilter, byte qualityOfService = 1, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    public Task UnsubscribeAsync(string topicFilter, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    public Task PublishAsync(MqttApplicationMessage message, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    public void ForceDisconnected() => IsConnected = false;

    public ValueTask DisposeAsync()
    {
        DisposeCount++;
        if (DisposeCount > 1) throw new ObjectDisposedException(nameof(SemaphoreSlim));
        IsConnected = false;
        return ValueTask.CompletedTask;
    }
}

sealed class StaticTaskLauncher(OtaTaskState state) : IOtaTaskLauncher
{
    public int CallCount { get; private set; }

    public Task<OtaTaskResult> StartAndWaitAsync(OtaTask task, CancellationToken cancellationToken)
    {
        CallCount++;
        return Task.FromResult(new OtaTaskResult(state, state.ToString(), DateTimeOffset.Now));
    }
}

sealed class SequenceTaskLauncher(params OtaTaskState[] states) : IOtaTaskLauncher
{
    private readonly Queue<OtaTaskState> _states = new(states);

    public Task<OtaTaskResult> StartAndWaitAsync(OtaTask task, CancellationToken cancellationToken)
    {
        var state = _states.Count > 0 ? _states.Dequeue() : OtaTaskState.Succeeded;
        return Task.FromResult(new OtaTaskResult(state, state.ToString(), DateTimeOffset.Now));
    }
}

sealed class ScriptedTestPlanExecutor : IOtaTestPlanItemExecutor
{
    private readonly Queue<OtaTaskState> _executionStates;
    private int _activeExecutions;

    public ScriptedTestPlanExecutor(IEnumerable<OtaTaskState>? executionStates = null)
        => _executionStates = new Queue<OtaTaskState>(executionStates ?? []);

    public List<Guid> ExecutionOrder { get; } = [];

    public int MaximumConcurrentExecutions { get; private set; }

    public int VerifyCallCount { get; private set; }

    public int CancelCallCount { get; private set; }

    public Guid? PreflightFailureItemId { get; init; }

    public bool BlockExecution { get; init; }

    public TaskCompletionSource<bool> ExecutionStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task<string?> ValidatePlanAsync(OtaTestPlanTemplate plan, CancellationToken cancellationToken)
        => Task.FromResult<string?>(null);

    public Task<OtaTestPlanPreparationResult> PreflightAsync(
        OtaTestPlanItemTemplate item,
        bool justInTime,
        CancellationToken cancellationToken)
    {
        if (item.Id == PreflightFailureItemId)
        {
            return Task.FromResult(OtaTestPlanPreparationResult.Failure("模拟预检失败。"));
        }
        var task = new OtaTask
        {
            Mode = item.Mode,
            DeviceType = item.DeviceType,
            GatewayId = item.GatewayId,
            OldVersion = item.OldVersion,
            NewVersion = item.NewVersion,
            Target = OtaTaskTarget.Broadcast(),
        };
        return Task.FromResult(OtaTestPlanPreparationResult.Success(new OtaTestPlanPreparedItem(item, task)));
    }

    public async Task<OtaTestPlanOperationResult> ExecuteAsync(
        OtaTestPlanPreparedItem item,
        CancellationToken cancellationToken)
    {
        ExecutionOrder.Add(item.Template.Id);
        var active = Interlocked.Increment(ref _activeExecutions);
        MaximumConcurrentExecutions = Math.Max(MaximumConcurrentExecutions, active);
        ExecutionStarted.TrySetResult(true);
        try
        {
            if (BlockExecution)
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }
            else
            {
                await Task.Yield();
            }
            var state = _executionStates.Count == 0 ? OtaTaskState.Succeeded : _executionStates.Dequeue();
            return new OtaTestPlanOperationResult(state, $"模拟执行 {state}。");
        }
        finally
        {
            Interlocked.Decrement(ref _activeExecutions);
        }
    }

    public Task<OtaTestPlanOperationResult> VerifyAsync(
        OtaTestPlanPreparedItem item,
        CancellationToken cancellationToken)
    {
        VerifyCallCount++;
        return Task.FromResult(new OtaTestPlanOperationResult(OtaTaskState.Succeeded, "模拟版本复查通过。"));
    }

    public Task CancelAsync(CancellationToken cancellationToken)
    {
        CancelCallCount++;
        return Task.CompletedTask;
    }
}
