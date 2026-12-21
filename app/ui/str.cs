namespace rschat;

/// All user-facing text in one place, so a later translation touches a single file.
static class Str
{
    public const string App = "RS Chat";
    public const string Starting = "Đang khởi động lõi…";
    public const string StartingHint = "Việc này chỉ mất vài giây.";
    public const string LoginTitle = "Đăng nhập bằng mã QR";
    public const string LoginHint = "Mở Zalo trên điện thoại, chọn quét mã QR rồi quét mã này.";
    public const string ScannedTitle = "Đã quét mã";
    public const string ScannedHint = "{0} đã quét mã. Hãy xác nhận đăng nhập trên điện thoại.";
    public const string LoginFailedTitle = "Đăng nhập không thành công";
    public const string ExpiredTitle = "Phiên đăng nhập đã hết hạn";
    public const string ExpiredHint = "Quét mã QR để đăng nhập lại.";
    public const string DownTitle = "Lõi RS Chat đã dừng";
    public const string Retry = "Thử lại";
    public const string PickThread = "Chọn một cuộc trò chuyện để bắt đầu";
    public const string TypeHint = "Nhập tin nhắn…";
    public const string Send = "Gửi";
    public const string SendFailed = "Gửi tin nhắn không thành công: ";
    public const string HistoryFailed = "Không tải được tin nhắn đã lưu. Chọn lại hội thoại để thử lại.";
    public const string Older = "Tải thêm";
    public const string ReachedStart = "Đã tới tin nhắn đầu tiên của hội thoại.";
    public const string EmptyGroup = "Chưa có tin nhắn nào được lưu cho hội thoại này.";
    public const string EmptyDirect = "Chưa có tin nhắn đã lưu cho hội thoại 1-1 này. Tin nhắn cũ của hội thoại 1-1 không lấy được từ máy chủ, chỉ có thể lấy bằng đồng bộ từ điện thoại (RS Chat chưa hỗ trợ).";
    public const string NoText = "[Nội dung không hiển thị được]";
    public const string Unreachable = "Không kết nối được máy chủ, đang thử lại.";
    public const string HostError = "Lỗi từ lõi: ";
    public const string HostMissing = "Không tìm thấy rschat_host.exe cạnh ứng dụng.";
    public const string HostExited = "Lõi đã thoát (mã {0}).";
    public const string HostClosed = "Lõi đã đóng kết nối.";
    public const string HostTimeout = "Lõi không phản hồi kịp.";
    public const string Protocol = "Lõi dùng giao thức khác ứng dụng; hãy cài lại cùng một bản.";
}
