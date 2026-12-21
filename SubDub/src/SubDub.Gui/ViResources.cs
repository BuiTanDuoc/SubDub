using System.Globalization;
using Sunny.UI;

namespace SubDub.Gui;

/// <summary>Chuỗi tiếng Việt cho các hộp thoại / control dựng sẵn của SunnyUI (mặc định là tiếng Trung).</summary>
public sealed class ViResources : UIBuiltInResources
{
    public override CultureInfo CultureInfo => CultureInfo.GetCultureInfo("vi-VN");

    public ViResources()
    {
        InfoTitle = "Thông báo";
        SuccessTitle = "Thành công";
        WarningTitle = "Cảnh báo";
        ErrorTitle = "Lỗi";
        AskTitle = "Xác nhận";
        InputTitle = "Nhập";
        SelectTitle = "Chọn";
        CloseAll = "Đóng tất cả";
        OK = "Đồng ý";
        Cancel = "Hủy";
        Yes = "Có";
        No = "Không";
        GridNoData = "[Không có dữ liệu]";
        GridDataLoading = "Đang tải dữ liệu...";
        GridDataSourceException = "Nguồn dữ liệu phải là DataTable hoặc List";
        SystemProcessing = "Đang xử lý, vui lòng chờ...";
        Monday = "T2";
        Tuesday = "T3";
        Wednesday = "T4";
        Thursday = "T5";
        Friday = "T6";
        Saturday = "T7";
        Sunday = "CN";
        Prev = "Trước";
        Next = "Sau";
        SelectPageLeft = "Trang";
        SelectPageRight = "";
        January = "Th1";
        February = "Th2";
        March = "Th3";
        April = "Th4";
        May = "Th5";
        June = "Th6";
        July = "Th7";
        August = "Th8";
        September = "Th9";
        October = "Th10";
        November = "Th11";
        December = "Th12";
        Today = "Hôm nay";
        Search = "Tìm";
        Clear = "Xóa";
        Open = "Mở";
        Save = "Lưu";
        All = "Tất cả";
        EditorCantEmpty = "Không được để trống";
    }

    /// <summary>Đăng ký và bật tiếng Việt cho SunnyUI. Gọi trước khi tạo form.</summary>
    public static void Apply()
    {
        var vi = new ViResources();
        UIStyles.BuiltInResources[vi.CultureInfo.LCID] = vi;
        UIStyles.CultureInfo = vi.CultureInfo;
    }
}
