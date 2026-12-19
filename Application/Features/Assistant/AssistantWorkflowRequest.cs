using System.Text.RegularExpressions;

namespace APCS.Application.Features.Assistant;

internal static partial class AssistantWorkflowRequest
{
    public static bool RequestsArrangement(string message) =>
        EnglishCommand().IsMatch(message) || VietnameseCommand().IsMatch(message);

    public static bool RequestsSave(string message) => SaveCommand().IsMatch(message);

    public static bool RequestsRun(string message) => RunCommand().IsMatch(message);

    public static bool RequestsNodeMove(string message) => MoveCommand().IsMatch(message);

    [GeneratedRegex(@"\A\s*(?:podi\s*[,!:]?\s*)?(?:(?:please|(?:can|could|would) you)\s+)?(?:rearrange|arrange|reorganize|tidy(?: up)?|lay out|auto[ -]?layout)(?:[\s.!?]*\z|\s+(?:(?:the|this|my|our|these|those)\s+)?(?:layout|canvas|workflow|nodes|steps|it|them|vertically|horizontally)\b(?!\s+(?:how|why)))", RegexOptions.IgnoreCase)]
    private static partial Regex EnglishCommand();

    [GeneratedRegex(@"\A\s*(?:podi\s*[,!:]?\s*)?(?:(?:hãy|hay|vui lòng|vui long|(?:bạn|ban) (?:có thể|co the)|(?:giúp|giup) (?:mình|minh|tôi|toi|tui))\s+)?(?:sắp xếp|sap xep|xếp lại|xep lai|dàn lại|dan lai|bố trí lại|bo tri lai|căn chỉnh|can chinh)(?:\s+(?:lại|lai))?(?:\s+(?:cho|giúp|giup)\s+(?:mình|minh|tôi|toi|tui))?(?:\s*(?:đi|di|nhé|nhe|nha)?[\s.!?]*\z|\s+(?:quy trình|quy trinh|workflow|canvas|bố cục|bo cuc|các (?:nút|bước)|cac (?:nut|buoc)|dọc|doc|ngang|cho gọn|cho gon|theo chiều|theo chieu)\b(?!\s+(?:như thế nào|nhu the nao|thế nào|the nao|tại sao|tai sao)))", RegexOptions.IgnoreCase)]
    private static partial Regex VietnameseCommand();

    private const string CommandLead = @"(?:\A\s*(?:podi\s*[,!:]?\s*)?|\s+(?:and|then|và|va|rồi|roi)\s+)(?:(?:please|(?:can|could|would) you|hãy|hay|vui lòng|vui long)\s+)?";
    private const string CommandTail = @"(?:[\s.!?]*\z|\s+(?:it|this|again|now|đi|di|nhé|nhe|lại|lai|thử|thu|(?:(?:the|this|my)\s+)?workflow|quy trình|quy trinh)\b(?!\s+(?:how|why|như thế nào|nhu the nao|thế nào|the nao))|\s+(?:and|then|và|va|rồi|roi)\s+)";

    [GeneratedRegex(CommandLead + @"(?:save|lưu|luu)" + CommandTail, RegexOptions.IgnoreCase)]
    private static partial Regex SaveCommand();

    [GeneratedRegex(CommandLead + @"(?:run|start|execute|chạy|chay|khởi chạy|khoi chay)" + CommandTail, RegexOptions.IgnoreCase)]
    private static partial Regex RunCommand();

    [GeneratedRegex(CommandLead + @"(?:move|reposition|shift|dời|doi|di chuyển|di chuyen|chuyển vị trí|chuyen vi tri|kéo|keo)\s+", RegexOptions.IgnoreCase)]
    private static partial Regex MoveCommand();
}
