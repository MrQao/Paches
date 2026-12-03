using System.Text.RegularExpressions;

// Local movement commands take effect before any network request or generated action.
public static class ConversationCommand
{
    private static string Normalize(string text)
    {
        return Regex.Replace((text ?? "").ToLowerInvariant(), @"[\s，。！？、,.!?；;：:]+", "");
    }
    public static bool IsDismissal(string text)
    {
        foreach (string clause in Regex.Split(text ?? "", @"[，。！？,.!?；;\r\n]+"))
            if (IsDismissalClause(clause)) return true;
        return false;
    }
    private static bool IsDismissalClause(string text)
    {
        return Regex.IsMatch(Normalize(text),
            @"^(?:(?:paches|帕奇斯|帕奇|你|请|麻烦你|可以|能不能|先|快|给我))*" +
            @"(?:走开|滚开|离开|结束对话|结束交流|停止对话|停止交流|别聊了|不聊了|离我远点|离我远一点|别跟着我|不要跟着我|别跟我|不要跟我|别跟随我|不要跟随我|停止跟随|停止跟着我|不用跟着我|别再跟着我|不要再跟着我|别跟|不要跟|不用跟|别靠近我|不要靠近我|自己去玩|一边去)" +
            @"(?:一下|一点|点|儿|了|吧|啊|呀|好吗|好不好|谢谢)*$");
    }
    public static bool IsRecall(string text)
    {
        return Regex.IsMatch(Normalize(text),
            @"^(?:(?:paches|帕奇斯|帕奇|你|请|麻烦你|先|快))*" +
            @"(?:过来|回来|到我这里来|来我这里|跟着我|跟我来|继续跟随|继续跟着我)(?:一下|吧|啊|呀|好吗)*$");
    }
}
