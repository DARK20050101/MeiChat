namespace VPet.Plugin.MeiChat.Agent
{
    /// <summary>
    /// 桌宠动作辅助方法（VPet 内部 API 的反射调用统一入口）
    /// </summary>
    internal static class WorkHelper
    {
        /// <summary>通过 WorkTimer 反射停止工作，重置到正常状态</summary>
        public static void StopWork(VPet_Simulator.Core.Main main, string reason = "user_stop")
        {
            if (main.State != VPet_Simulator.Core.Main.WorkingState.Work) return;
            try
            {
                if (main.WorkTimer != null)
                {
                    var stopMethod = main.WorkTimer.GetType().GetMethod("Stop");
                    stopMethod?.Invoke(main.WorkTimer, new object?[] { null, reason });
                }
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"[MeiChat] WorkHelper.StopWork: {ex.Message}"); }
            main.State = VPet_Simulator.Core.Main.WorkingState.Nomal;
        }

        /// <summary>停止工作并重置到正常状态</summary>
        public static void StopWorkAndReset(VPet_Simulator.Core.Main main, string reason = "user_stop")
        {
            StopWork(main, reason);
            main.State = VPet_Simulator.Core.Main.WorkingState.Nomal;
            main.DisplayDefault();
        }
    }
}
