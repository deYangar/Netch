namespace Netch.Models;

/// <summary>自定义内核的四种启动模式（阶段 9，上游同款语义）</summary>
public enum CustomCoreMode
{
    /// <summary>任意第三方命令行程序：参数模板（必填）+ 可选配置模板</summary>
    CliArguments = 0,

    /// <summary>用户自己的 mihomo：我们的 MihomoConfig 生成配置</summary>
    MihomoConfig = 1,

    /// <summary>用户自己的 sing-box：我们的 SingboxConfigUtils 生成配置</summary>
    SingboxConfig = 2,

    /// <summary>用户自己的 xray：我们的 V2rayConfigUtils 生成配置（不受内置「仅 XHTTP」限制，拍板 ⑤ 的出路）</summary>
    XrayConfig = 3
}

/// <summary>按协议绑定的自定义内核（阶段 9）：对齐上游 CustomCore，Protocol 用我们的 Type 字符串</summary>
public class CustomCore
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name { get; set; } = string.Empty;

    /// <summary>绑定的协议（= Server.Type 字符串）</summary>
    public string Protocol { get; set; } = "SS";

    public string ExecutablePath { get; set; } = string.Empty;

    public CustomCoreMode Mode { get; set; } = CustomCoreMode.CliArguments;

    public string ArgumentsTemplate { get; set; } = string.Empty;

    public string ConfigTemplate { get; set; } = string.Empty;

    public string ConfigFileExtension { get; set; } = ".json";

    /// <summary>该协议的默认内核（同协议只允许一个默认项）</summary>
    public bool IsProtocolDefault { get; set; }
}
