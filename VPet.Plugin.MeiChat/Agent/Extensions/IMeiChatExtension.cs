namespace VPet.Plugin.MeiChat.Agent.Extensions
{
    /// <summary>
    /// MeiChat 扩展包接口
    /// 扩展包放在 plugin/extensions/ 目录下，启动时自动加载
    /// </summary>
    public interface IMeiChatExtension
    {
        /// <summary>扩展包显示名称</summary>
        string Name { get; }

        /// <summary>注册工具到 ToolRegistry</summary>
        void RegisterTools(ToolRegistry registry);

        /// <summary>初始化（在注册工具前调用）</summary>
        void Initialize(Main plugin);
    }
}
