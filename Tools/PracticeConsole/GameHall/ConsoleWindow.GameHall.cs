using System;

namespace Moniqi.Desktop
{
    public partial class ConsoleWindow
    {
        private void InitializeGameHall()
        {
            gameHall.Lab.CheckTarget = CheckLabTarget;
            gameHall.PageChanged = () =>
            {
                if (IsLoaded && page == 4) Dispatcher.BeginInvoke(new Action(RefreshGameHall));
            };
        }

        private string CheckLabTarget()
        {
            if (page != 4 || !gameHall.InLab || !gameHall.IsVisible) return "请先打开动作练习场。";
            if (boundGame == null) return GameInstance.Items.Count > 1 ? "请在右上角选择要练习的客户端。" : "请登录练习客户端并进入旅馆客房。";
            if (!scopedPipe) return "请确认游戏已加载配套版本的塔塔露帮手。";
            if (gameHall.CardsActive) return "请先结束当前牌局。";
            if (client.View.Snapshot?.practiceFramework == "soil" && !gameHall.CardsConfirmed) return "正在确认牌室状态…";
            return null;
        }

        // Both pages follow the existing process claim. Switching clients cancels a pending lab launch.
        private void RefreshGameHall()
        {
            if (page != 4) return;
            gameHall.Target(boundGame);
            if (!gameHall.InLab || client.View.Snapshot?.practiceFramework == "soil") gameHall.Poll();
            if (gameHall.InLab)
            {
                var problem = CheckLabTarget();
                gameHall.Lab.Refresh(problem == null ? client : null, problem);
            }
            gameHall.CardsTab.IsEnabled = !gameHall.Lab.Pending;
        }
    }
}
