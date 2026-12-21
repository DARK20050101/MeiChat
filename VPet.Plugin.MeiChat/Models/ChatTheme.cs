using System.Text.Json.Serialization;

namespace VPet.Plugin.MeiChat.Models
{
    /// <summary>聊天窗口主题配色</summary>
    public class ChatTheme
    {
        // ===== 预设主题 =====
        public static readonly ChatTheme LightBlue = new()
        {
            Name = "淡蓝",
            HeaderBg = "#EAF3F9",
            MessageBg = "#F0F6FA",
            HeaderText = "#3A5A7A",
            NameLabel = "#7A9AB5",
            AiAvatarBg = "#B0C8E0",
            AiBubbleBg = "#FFFFFF",
            TextColor = "#3D3D3D",
            UserBubbleBg = "#C8E0F0",
            UserAvatarBg = "#B0C8E0",
            TypingBg = "#E0EDF5",
            InputBg = "#EAF3F9",
            AttachBtnBg = "#D0E0EE",
            SendBtnBg = "#5A9CC9"
        };

        public static readonly ChatTheme WarmGray = new()
        {
            Name = "暖灰",
            HeaderBg = "#F5F2ED",
            MessageBg = "#F8F5F1",
            HeaderText = "#5D4E46",
            NameLabel = "#A89890",
            AiAvatarBg = "#C9BDB2",
            AiBubbleBg = "#FFFFFF",
            TextColor = "#3D3D3D",
            UserBubbleBg = "#D4C5B2",
            UserAvatarBg = "#C9BDB2",
            TypingBg = "#F0E8E0",
            InputBg = "#F5F2ED",
            AttachBtnBg = "#E8DDD0",
            SendBtnBg = "#C4956A"
        };

        public static readonly ChatTheme Dark = new()
        {
            Name = "暗夜",
            HeaderBg = "#1E1E1E",
            MessageBg = "#252525",
            HeaderText = "#E0E0E0",
            NameLabel = "#888888",
            AiAvatarBg = "#3A3A3A",
            AiBubbleBg = "#2D2D2D",
            TextColor = "#E8E8E8",
            UserBubbleBg = "#3A5A7A",
            UserAvatarBg = "#3A3A3A",
            TypingBg = "#2A2A2A",
            InputBg = "#1E1E1E",
            AttachBtnBg = "#3A3A3A",
            SendBtnBg = "#5A9CC9"
        };

        public static readonly ChatTheme CleanWhite = new()
        {
            Name = "纯白",
            HeaderBg = "#FFFFFF",
            MessageBg = "#F8F8F8",
            HeaderText = "#333333",
            NameLabel = "#999999",
            AiAvatarBg = "#E0E0E0",
            AiBubbleBg = "#FFFFFF",
            TextColor = "#333333",
            UserBubbleBg = "#E8E8E8",
            UserAvatarBg = "#E0E0E0",
            TypingBg = "#F0F0F0",
            InputBg = "#FFFFFF",
            AttachBtnBg = "#E8E8E8",
            SendBtnBg = "#4A90D9"
        };

        public static readonly ChatTheme Mint = new()
        {
            Name = "薄荷",
            HeaderBg = "#EDF7F5",
            MessageBg = "#F2F9F7",
            HeaderText = "#3A7A6A",
            NameLabel = "#7AB5A5",
            AiAvatarBg = "#B0E0D5",
            AiBubbleBg = "#FFFFFF",
            TextColor = "#3D3D3D",
            UserBubbleBg = "#C8EDE5",
            UserAvatarBg = "#B0E0D5",
            TypingBg = "#E0F5F0",
            InputBg = "#EDF7F5",
            AttachBtnBg = "#D0EDE5",
            SendBtnBg = "#5AB5A0"
        };

        public static readonly ChatTheme Custom = new()
        {
            Name = "自定义",
            HeaderBg = "#EAF3F9", MessageBg = "#F0F6FA", HeaderText = "#3A5A7A",
            NameLabel = "#7A9AB5", AiAvatarBg = "#B0C8E0", AiBubbleBg = "#FFFFFF",
            TextColor = "#3D3D3D", UserBubbleBg = "#C8E0F0", UserAvatarBg = "#B0C8E0",
            TypingBg = "#E0EDF5", InputBg = "#EAF3F9", AttachBtnBg = "#D0E0EE", SendBtnBg = "#5A9CC9"
        };

        /// <summary>所有预设列表</summary>
        public static ChatTheme[] Presets => new[] { LightBlue, WarmGray, Dark, CleanWhite, Mint, Custom };

        // ===== 属性 =====
        public string Name { get; set; } = "淡蓝";

        // 头部
        public string HeaderBg { get; set; } = "#EAF3F9";
        public string HeaderText { get; set; } = "#3A5A7A";
        // 消息区
        public string MessageBg { get; set; } = "#F0F6FA";
        // 标签
        public string NameLabel { get; set; } = "#7A9AB5";
        // AI 头像
        public string AiAvatarBg { get; set; } = "#B0C8E0";
        // 气泡
        public string AiBubbleBg { get; set; } = "#FFFFFF";
        public string UserBubbleBg { get; set; } = "#C8E0F0";
        public string UserAvatarBg { get; set; } = "#B0C8E0";
        // 文字
        public string TextColor { get; set; } = "#3D3D3D";
        // 打字中
        public string TypingBg { get; set; } = "#E0EDF5";
        // 输入区
        public string InputBg { get; set; } = "#EAF3F9";
        public string AttachBtnBg { get; set; } = "#D0E0EE";
        public string SendBtnBg { get; set; } = "#5A9CC9";

        [JsonIgnore] public string HeaderBgBrush => HeaderBg;
        [JsonIgnore] public string MessageBgBrush => MessageBg;
        [JsonIgnore] public string InputBgBrush => InputBg;

        /// <summary>深拷贝</summary>
        public ChatTheme Clone() => new()
        {
            Name = Name,
            HeaderBg = HeaderBg, MessageBg = MessageBg, HeaderText = HeaderText,
            NameLabel = NameLabel, AiAvatarBg = AiAvatarBg, AiBubbleBg = AiBubbleBg,
            TextColor = TextColor, UserBubbleBg = UserBubbleBg, UserAvatarBg = UserAvatarBg,
            TypingBg = TypingBg, InputBg = InputBg, AttachBtnBg = AttachBtnBg, SendBtnBg = SendBtnBg
        };
    }
}
