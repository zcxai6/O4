using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace PCL.Neo.Core.Service.Game;

/// <summary>
/// 崩溃原因标识。移植自 PCL-Community/PCL-CE 的 CrashCause，保持稳定的内部编号。
/// </summary>
public enum CrashCause
{
    Unknown,
    ExtractedModFile,
    MissingMixinBootstrap,
    OutOfMemory,
    UsingJdk,
    UnsupportedOpenGl,
    UsingOpenJ9,
    JavaTooNew,
    JavaIncompatible,
    InvalidModFileName,
    PixelFormatNotSupported,
    VeryShortOutput,
    IntelDriverAccessViolation,
    AmdDriverAccessViolation,
    NvidiaDriverAccessViolation,
    ManualDebugCrash,
    OpenGl1282,
    FileOrContentValidationFailed,
    ConfirmedModCrash,
    SuspectedModCrash,
    ModConfigCrash,
    ModMixinFailed,
    ModLoaderError,
    ModInitializationFailed,
    StackKeywordFound,
    StackModNameFound,
    OptiFineWorldLoadCrash,
    SpecificBlockCrash,
    SpecificEntityCrash,
    ResourcePackTooLarge,
    NoAnalyzableFile,
    X86JavaMemoryLimit,
    DuplicateMods,
    IncompatibleMods,
    OptiFineForgeIncompatible,
    FabricError,
    FabricSolutionProvided,
    ForgeError,
    OldForgeNewJavaIncompatible,
    MultipleForgeInInstanceJson,
    TooManyModsIdLimit,
    NightConfigBug,
    ShadersModWithOptiFine,
    IncompleteForgeInstallation,
    ModRequiresJava11,
    MissingDependencyOrWrongMcVersion
}

/// <summary>一条崩溃分析结果。</summary>
public sealed record CrashFinding(
    CrashCause Cause,
    string Reason,
    string? Suggestion,
    string Evidence,
    bool IsHighConfidence);

/// <summary>崩溃分析输出。</summary>
public sealed class CrashAnalysisResult
{
    public List<CrashFinding> Findings { get; } = [];
    public string RawLogPreview { get; set; } = "";
    public bool HasFinding => Findings.Count > 0;

    public void Add(CrashFinding finding)
    {
        // 同一原因只保留一条，证据合并
        var existing = Findings.FirstOrDefault(f => f.Cause == finding.Cause);
        if (existing is null)
        {
            Findings.Add(finding);
            return;
        }
        if (!string.IsNullOrWhiteSpace(finding.Evidence) &&
            !existing.Evidence.Contains(finding.Evidence, StringComparison.Ordinal))
        {
            Findings[Findings.IndexOf(existing)] = existing with
            {
                Evidence = existing.Evidence + " | " + finding.Evidence
            };
        }
    }

    /// <summary>格式化成给用户看的中文文本。</summary>
    public string FormatText()
    {
        if (!HasFinding)
        {
            return string.IsNullOrWhiteSpace(RawLogPreview)
                ? "游戏异常退出，但未找到可分析的相关日志文件。"
                : "游戏异常退出，暂时无法确定具体原因。原始输出：\n" + Trim(RawLogPreview, 400);
        }

        var paragraphs = new List<string>();
        foreach (var f in Findings.Take(3))
        {
            var p = "原因\n" + f.Reason;
            if (!string.IsNullOrWhiteSpace(f.Suggestion))
                p += "\n\n你可以尝试\n" + f.Suggestion;
            if (!f.IsHighConfidence)
                p += "\n（推测，仅供参考）";
            paragraphs.Add(p);
        }
        return string.Join("\n\n", paragraphs);
    }

    private static string Trim(string s, int max) =>
        s.Length <= max ? s : s[..max] + "…";
}

/// <summary>
/// 游戏崩溃日志分析器。规则库移植自 PCL-CE（CrashRuleCatalog + 中文文案），
/// 去掉了对 PCL-CE 基建（ApplicationRuntime / McInstance / Lang）的依赖，
/// 改为纯文本输入，方便 O4 在任意平台调用。
/// </summary>
public static class CrashAnalyzer
{
    /// <summary>
    /// 分析崩溃。logs 应包含 latest.log / debug.log / crash-reports/*.txt 的内容。
    /// </summary>
    public static CrashAnalysisResult Analyze(IEnumerable<string> logs)
    {
        var result = new CrashAnalysisResult();
        var text = string.Join("\n", logs.Where(l => !string.IsNullOrWhiteSpace(l)));
        if (string.IsNullOrWhiteSpace(text))
        {
            result.Add(new CrashFinding(CrashCause.NoAnalyzableFile,
                "游戏出现了问题，但未找到可分析的相关日志文件。", null, "", true));
            return result;
        }

        result.RawLogPreview = text;

        // 按规则顺序匹配，_Contains 规则默认 stopOnMatch，命中首条即返回。
        foreach (var rule in Rules)
        {
            if (!rule.Matches(text)) continue;
            result.Add(rule.ToFinding(text));
            if (rule.StopOnMatch) break;
        }

        // 规则未命中时，做一次堆栈关键词兜底
        if (!result.HasFinding)
        {
            var fallback = AnalyzeStackFallback(text);
            if (fallback is not null) result.Add(fallback);
        }

        return result;
    }

    private static CrashFinding? AnalyzeStackFallback(string text)
    {
        // 从堆栈里抓 ClassNotFoundException / NoClassDefFoundError 的类名
        var m = Regex.Match(text,
            @"(?:ClassNotFoundException|NoClassDefFoundError):\s*([\w.$]+)",
            RegexOptions.Multiline);
        if (m.Success)
        {
            var cls = m.Groups[1].Value;
            return new CrashFinding(CrashCause.StackKeywordFound,
                $"错误堆栈中找到了可能相关的类：{cls}",
                "检查对应模组是否安装、版本是否与当前游戏匹配。",
                cls, false);
        }
        return null;
    }

    private sealed class Rule
    {
        public required CrashCause Cause { get; init; }
        public required string[] Patterns { get; init; }
        public required MatchMode Mode { get; init; }
        public required string Reason { get; init; }
        public string? Suggestion { get; init; }
        public bool StopOnMatch { get; init; } = true;
        public bool HighConfidence { get; init; } = true;

        public bool Matches(string text) => Mode switch
        {
            MatchMode.Any => Patterns.Any(p => text.Contains(p, StringComparison.Ordinal)),
            MatchMode.All => Patterns.All(p => text.Contains(p, StringComparison.Ordinal)),
            _ => false
        };

        public CrashFinding ToFinding(string text)
        {
            var evidence = Mode == MatchMode.Any
                ? Patterns.FirstOrDefault(p => text.Contains(p, StringComparison.Ordinal)) ?? ""
                : string.Join(" | ", Patterns);
            return new CrashFinding(Cause, Reason, Suggestion, evidence, HighConfidence);
        }
    }

    private enum MatchMode { Any, All }

    private static Rule C(CrashCause cause, string reason, string? suggestion, params string[] patterns) =>
        new() { Cause = cause, Reason = reason, Suggestion = suggestion, Mode = MatchMode.Any, Patterns = patterns };

    private static Rule CAll(CrashCause cause, string reason, string? suggestion, params string[] patterns) =>
        new() { Cause = cause, Reason = reason, Suggestion = suggestion, Mode = MatchMode.All, Patterns = patterns };

    /// <summary>
    /// 规则库：移植自 PCL-CE CrashRuleCatalog，按 Fatal 优先级排列。
    /// 命中即停（stopOnMatch），所以顺序很重要。
    /// </summary>
    private static readonly Rule[] Rules =
    [
        C(CrashCause.ExtractedModFile,
            "检测到已被解压的模组文件。",
            "把模组文件夹重新压缩成 .jar 后放回 mods 目录。",
            "The directories below appear to be extracted jar files. Fix this before you continue.",
            "Extracted mod jars found, loading will NOT continue"),

        C(CrashCause.JavaTooNew,
            "当前 Java 版本对该游戏或加载器来说过高。",
            "换用 Java 8（1.12 及更早）或 Java 17（1.18+），1.13–1.17 用 Java 11。",
            "Unable to make protected final java.lang.Class java.lang.ClassLoader.defineClass",
            "java.lang.NoSuchFieldException: ucp",
            "because module java.base does not export",
            "java.lang.ClassNotFoundException: jdk.nashorn.api.scripting.NashornScriptEngineFactory",
            "java.lang.ClassNotFoundException: java.lang.invoke.LambdaMetafactory"),

        C(CrashCause.MultipleForgeInInstanceJson,
            "实例 JSON 中包含多个 Forge 版本参数。",
            "删除 .minecraft/versions 下对应版本 json 里重复的 fml.forgeVersion 参数。",
            "Found multiple arguments for option fml.forgeVersion, but you asked for only one"),

        C(CrashCause.UnsupportedOpenGl,
            "显卡驱动可能不支持游戏所需的 OpenGL 版本。",
            "更新显卡驱动，或降低游戏版本 / 关闭光影。",
            "The driver does not appear to support OpenGL"),

        C(CrashCause.UsingJdk,
            "游戏可能正在使用 JDK，或当前 Java 版本过高。",
            "改用 JRE（只用 Java 运行环境，不要用完整的 JDK）。",
            "java.lang.ClassCastException: java.base/jdk",
            "java.lang.ClassCastException: class jdk."),

        C(CrashCause.OptiFineForgeIncompatible,
            "OptiFine 与当前 Forge 或 Minecraft 版本可能不兼容。",
            "换用与当前 Forge / MC 版本匹配的 OptiFine，或移除 OptiFine。",
            "TRANSFORMER/net.optifine/net.optifine.reflect.Reflector.<clinit>(Reflector.java",
            "java.lang.NoSuchMethodError: 'void net.minecraft.client.renderer.texture.SpriteContents.<init>",
            "java.lang.NoSuchMethodError: 'java.lang.String com.mojang.blaze3d.systems.RenderSystem.getBackendDescription",
            "java.lang.NoSuchMethodError: 'void net.minecraft.client.renderer.block.model.BakedQuad.<init>",
            "java.lang.NoSuchMethodError: 'void net.minecraftforge.client.gui.overlay.ForgeGui.renderSelectedItemName",
            "java.lang.NoSuchMethodError: 'void net.minecraft.server.level.DistanceManager",
            "java.lang.NoSuchMethodError: 'net.minecraft.network.chat.FormattedText net.minecraft.client.gui.Font.ellipsize"),

        C(CrashCause.UsingOpenJ9,
            "当前使用的 OpenJ9 Java 可能与游戏、模组或加载器不兼容。",
            "换成 HotSpot 版本的 Java（Oracle / Temurin / Zulu 等）。",
            "Open J9 is not supported",
            "OpenJ9 is incompatible",
            ".J9VMInternals."),

        C(CrashCause.MissingMixinBootstrap,
            "缺少 MixinBootstrap，游戏无法继续加载。",
            "为当前加载器安装对应版本的 MixinBootstrap。",
            "java.lang.ClassNotFoundException: org.spongepowered.asm.launch.MixinTweaker"),

        C(CrashCause.PixelFormatNotSupported,
            "显卡驱动或操作系统不支持所需的像素格式。",
            "更新显卡驱动，或关闭光影 / 降低分辨率。",
            "Couldn't set pixel format",
            "Pixel format not accelerated"),

        C(CrashCause.ShadersModWithOptiFine,
            "同时安装了 Shaders 模组与 OptiFine。",
            "移除 Shaders 模组，OptiFine 已内置光影支持。",
            "java.lang.RuntimeException: Shaders Mod detected. Please remove it, OptiFine has built-in support for shaders."),

        C(CrashCause.OldForgeNewJavaIncompatible,
            "旧版 Forge 与当前 Java 版本不兼容。",
            "旧版 Forge 用 Java 8 启动。",
            "java.lang.NoSuchMethodError: sun.security.util.ManifestEntryVerifier"),

        C(CrashCause.OpenGl1282,
            "光影或资源包可能触发了 OpenGL 1282 错误。",
            "关闭光影 / 换低分辨率资源包 / 更新显卡驱动。",
            "1282: Invalid operation"),

        C(CrashCause.ResourcePackTooLarge,
            "资源包分辨率可能过高，或显卡性能不足。",
            "换用低分辨率资源包，或降低分配内存。",
            "Maybe try a lower resolution resourcepack?"),

        CAll(CrashCause.OptiFineWorldLoadCrash,
            "当前 OptiFine 版本可能导致世界加载失败。",
            "换用其他 OptiFine 版本或移除后重试。",
            "java.lang.NoSuchMethodError: net.minecraft.world.server.ChunkManager$ProxyTicketManager.shouldForceTicks(J)Z",
            "OptiFine"),

        C(CrashCause.JavaIncompatible,
            "当前 Java 版本与游戏或模组不兼容。",
            "按游戏版本切换 Java：1.12 及更早用 8，1.13–1.17 用 11，1.18+ 用 17。",
            "Unsupported class file major version",
            "Unsupported major.minor version"),

        C(CrashCause.NightConfigBug,
            "Night Config 读取配置时发生错误。",
            "删除 configs 目录下损坏的配置文件后重试。",
            "com.electronwill.nightconfig.core.io.ParsingException: Not enough data available"),

        C(CrashCause.IncompleteForgeInstallation,
            "Forge 安装不完整，缺少必要文件。",
            "在下载页重新安装对应版本的 Forge。",
            "Cannot find launch target fmlclient, unable to launch"),

        CAll(CrashCause.IncompleteForgeInstallation,
            "Forge 安装不完整，缺少必要文件。",
            "在下载页重新安装对应版本的 Forge。",
            "Invalid paths argument, contained no existing paths",
            @"libraries\net\minecraftforge\fmlcore"),

        C(CrashCause.InvalidModFileName,
            "某个模组文件名包含 Java 不支持的特殊字符。",
            "把模组文件名改成纯英文、数字、下划线和点。",
            "Invalid module name: '' is not a Java identifier"),

        C(CrashCause.ModRequiresJava11,
            "部分已安装模组需要 Java 11 或更高版本。",
            "改用 Java 11 或更高版本启动。",
            "has been compiled by a more recent version of the Java Runtime (class file version 55.0), this version of the Java Runtime only recognizes class file versions up to",
            "java.lang.RuntimeException: java.lang.NoSuchMethodException: no such method: sun.misc.Unsafe.defineAnonymousClass(Class,byte[],Object[])Class/invokeVirtual",
            "java.lang.IllegalArgumentException: The requested compatibility level JAVA_11 could not be set. Level is not supported by the active JRE or ASM version"),

        C(CrashCause.X86JavaMemoryLimit,
            "当前使用的是 32 位 Java，无法分配游戏所需的内存。",
            "换成 64 位 Java 和 64 位操作系统。",
            "Invalid maximum heap size"),

        C(CrashCause.TooManyModsIdLimit,
            "模组数量过多，超出了旧版 Minecraft 的 ID 限制。",
            "减少模组数量，或升级到支持大批模组的 MC 版本。",
            "maximum id range exceeded"),

        C(CrashCause.ManualDebugCrash,
            "这是手动触发的调试崩溃，游戏本身通常没有问题。",
            null,
            "Manually triggered debug crash"),

        // 内存不足：放最后，避免被更具体的规则抢先
        C(CrashCause.OutOfMemory,
            "Minecraft 内存不足，无法继续运行。",
            "在设置里调高最大内存分配，或减少同时加载的模组 / 资源包。",
            "java.lang.OutOfMemoryError",
            "Java heap space"),

        // Fabric / Forge 自带错误信息（低优先级，提示用户看原文）
        C(CrashCause.FabricError,
            "Fabric 可能已经提供了错误信息。",
            "查看日志里 Fabric 给出的具体提示。",
            "Fabric Mod Loader"),
    ];
}
