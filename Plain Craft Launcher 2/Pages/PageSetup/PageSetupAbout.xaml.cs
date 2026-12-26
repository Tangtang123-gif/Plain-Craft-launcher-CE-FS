using System.Collections.ObjectModel;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Input;
using PCL.Core.App.Localization;
using PCL.Core.IO.Net.Http;
using PCL.Core.Utils;

namespace PCL;

public partial class PageSetupAbout
{
    // 彩蛋：点击头像次数
    private int clickCount;

    private new bool isLoaded;

    public PageSetupAbout()
    {
        InitializeComponent();
        Loaded += PageOtherAbout_Loaded;
    }

    public ObservableCollection<GitHubContributor> Contributors { get; set; } = new();

    private void PageOtherAbout_Loaded(object sender, RoutedEventArgs e)
    {
        // 重复加载部分
        PanBack.ScrollToHome();

        // 非重复加载部分
        if (isLoaded)
            return;
        isLoaded = true;

        ItemAboutPcl.Info = ItemAboutPcl.Info.Replace("%VERSION%", ModBase.versionBaseName)
            .Replace("%VERSIONCODE%", ModBase.versionCode.ToString()).Replace("%BRANCH%", ModBase.versionBranchName)
            .Replace("%COMMIT_HASH%", ModBase.commitHashShort);

        if (!Lang.IsChineseMainland)
        {
            ItemMcmod.Visibility = Visibility.Collapsed;
            BtnMcmod.Visibility = Visibility.Collapsed;
            ImgMcmod.Visibility = Visibility.Collapsed;
            RowMcmod.Height = new GridLength(0);
        }

        LoadContributersAsync();
    }

    private async void LoadContributersAsync()
    {
        try
        {
            // 【核心修改】贡献者数据必须走 API 端点，不能直接请求仓库主页（HTML 无法反序列化为 JSON）
            // 主仓库在 Gitee 且为公开仓库；Gitee API v5 的 contributors 返回字段与 GitHub 兼容（login / avatar_url）
            using (var response = await HttpRequest
                       .Create("https://gitee.com/api/v5/repos/tangbaoer141213/PCL-CE-FS-laun/contributors").SendAsync())
            {
                response.EnsureSuccessStatusCode();
                var cos = await response.AsJsonAsync<List<GitHubContributor>>(JsonCompat.SerializerOptions);
                if (cos is null) return; // 远端返回字面量 null 时保护，避免遍历空引用
                Contributors.Clear();
                foreach (var item in cos)
                {
                    if (string.IsNullOrEmpty(item.Login)) continue; // 过滤关键字段为空的脏数据，避免绑定异常
                    Contributors.Add((GitHubContributor)item);
                }
            }
        }
        catch (Exception ex)
        {
            ModBase.Log(ex, "加载贡献者信息失败（可能是仓库地址错误或网络不通）");
        }
    }

    private void ImgPCLCommunity_Click(object sender, MouseButtonEventArgs e)
    {
        ModAnimation.AniStart(new[] { ModAnimation.AaRotateTransform(sender, 360d) });
    }

    // 点 PCL 头像的彩蛋（这部分逻辑保留，但文案去语言包里改）
    private void ImgPCLLogo_Click(object sender, MouseButtonEventArgs e)
    {
        if (clickCount < 200)
        {
            clickCount += 1;
            switch (clickCount)
            {
                case 5:
                    {
                        HintService.Hint(Lang.Text("Setup.About.EasterEgg.NiceClick"));
                        break;
                    }
                case 15:
                    {
                        HintService.Hint(Lang.Text("Setup.About.EasterEgg.StillClicking"));
                        break;
                    }
                case 25:
                    {
                        switch (ModMain.MyMsgBox(Lang.Text("Setup.About.EasterEgg.Bored.Message"), Lang.Text("Setup.About.EasterEgg.Bored.Title"), Lang.Text("Setup.About.EasterEgg.Bored.Yes"), Lang.Text("Setup.About.EasterEgg.Bored.No")))
                        {
                            case 2:
                                {
                                    HintService.Hint(Lang.Text("Setup.About.EasterEgg.Bored.Response"));
                                    break;
                                }
                        }
                        break;
                    }
                case 50:
                    {
                        HintService.Hint(Lang.Text("Setup.About.EasterEgg.Encouragement"));
                        break;
                    }
                case 75:
                    {
                        HintService.Hint(Lang.Text("Setup.About.EasterEgg.HiddenTheme"));
                        break;
                    }
                case 100:
                    {
                        HintService.Hint(Lang.Text("Setup.About.EasterEgg.StillStaring"));
                        break;
                    }
                case 130:
                    {
                        HintService.Hint(Lang.Text("Setup.About.EasterEgg.NothingBehind"));
                        break;
                    }
                case 150:
                    {
                        switch (ModMain.MyMsgBox(Lang.Text("Setup.About.EasterEgg.Tired.Message1"), Lang.Text("Setup.About.EasterEgg.Tired.Title1"), Lang.Text("Setup.About.EasterEgg.Tired.Exhausted"), Lang.Text("Setup.About.EasterEgg.Tired.NotTired")))
                        {
                            case 1:
                                {
                                    HintService.Hint(Lang.Text("Setup.About.EasterEgg.Tired.StopClicking"));
                                    break;
                                }
                            case 2:
                                {
                                    switch (ModMain.MyMsgBox(Lang.Text("Setup.About.EasterEgg.Tired.Message2"), Lang.Text("Setup.About.EasterEgg.Tired.Title2"), Lang.Text("Setup.About.EasterEgg.Tired.Exhausted"), Lang.Text("Setup.About.EasterEgg.Tired.NotTired")))
                                    {
                                        case 1:
                                            {
                                                HintService.Hint(Lang.Text("Setup.About.EasterEgg.Tired.StopClicking"));
                                                break;
                                            }
                                        case 2:
                                            {
                                                switch (ModMain.MyMsgBox(Lang.Text("Setup.About.EasterEgg.Tired.Message3"), Lang.Text("Setup.About.EasterEgg.Tired.Title3"), Lang.Text("Setup.About.EasterEgg.Tired.Exhausted"), Lang.Text("Setup.About.EasterEgg.Tired.ReallyNotTired")))
                                                {
                                                    case 1:
                                                        {
                                                            HintService.Hint(Lang.Text("Setup.About.EasterEgg.Tired.StopClicking"));
                                                            break;
                                                        }
                                                    case 2:
                                                        {
                                                            HintService.Hint(Lang.Text("Setup.About.EasterEgg.Tired.FinallyGiveUp"));
                                                            break;
                                                        }
                                                }
                                                break;
                                            }
                                    }
                                    break;
                                }
                        }
                        break;
                    }
                case 200:
                    {
                        HintService.Hint(Lang.Text("Setup.About.EasterEgg.ClickDisabled"));
                        ImgPCLLogo.IsHitTestVisible = false;
                        return;
                    }
            }

            // 抖动动画
            var rand = new Random();
            var mx = rand.Next(-1, 1);
            if (mx == 0) mx = 1;
            var my = rand.Next(-1, 1);
            if (my == 0) my = 1;
            ModAnimation.AniStart(new[]
            {
                ModAnimation.AaTranslateX(sender, mx, 0), ModAnimation.AaTranslateY(sender, my, 0),
                ModAnimation.AaTranslateX(sender, -mx, 0, 100), ModAnimation.AaTranslateY(sender, -my, 0, 100)
            });
        }
    }

    public class GitHubContributor
    {
        [JsonPropertyName("login")] public string Login { get; set; }

        [JsonPropertyName("avatar_url")] public string AvatarUrl { get; set; }

        [JsonPropertyName("html_url")] public string HtmlUrl { get; set; }

        [JsonPropertyName("contributions")] public int Contributions { get; set; }
    }
}