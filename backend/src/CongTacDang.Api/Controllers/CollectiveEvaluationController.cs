using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using CongTacDang.Api.Authorization;
using CongTacDang.Application.Common.Models;
using CongTacDang.Application.Common.Security;
using CongTacDang.Application.DTOs;
using CongTacDang.Application.Services;

namespace CongTacDang.Api.Controllers;

/// <summary>Quản lý hồ sơ tập thể M06-M08 và biên bản hội nghị M12-M13.</summary>
[ApiController]
[Route("api/evaluations")]
[Authorize]
public class CollectiveEvaluationController : ControllerBase
{
    private readonly ICollectiveEvaluationService _service;

    public CollectiveEvaluationController(ICollectiveEvaluationService service)
    {
        _service = service;
    }

    /// <summary>Lấy hồ sơ đánh giá tập thể trong một kỳ.</summary>
    [HttpGet("collective-records")]
    [RequireAnyPermission(PermissionCodes.EvaluationRead, PermissionCodes.CollectiveManage)]
    public async Task<IActionResult> GetCollectiveRecords([FromQuery] Guid periodId, [FromQuery] string? form)
    {
        var records = await _service.GetCollectiveRecordsAsync(periodId, GetCurrentUserId(), form);
        return Ok(ApiResponse<List<CollectiveEvaluationRecordDto>>.Ok(records, "Lấy hồ sơ tập thể thành công."));
    }

    /// <summary>Theo dõi tổ chức Đảng đã/chưa lập Mẫu 06, 07, 08 trong kỳ (chỉ hiển thị).</summary>
    [HttpGet("collective-records/tracking")]
    [RequireAnyPermission(PermissionCodes.EvaluationRead, PermissionCodes.CollectiveManage)]
    public async Task<IActionResult> GetCollectiveTracking([FromQuery] Guid periodId)
    {
        var tracking = await _service.GetTrackingAsync(periodId);
        return Ok(ApiResponse<CollectiveTrackingDto>.Ok(tracking, "Lấy theo dõi hồ sơ tập thể thành công."));
    }

    /// <summary>Người chọn được làm người phụ trách Mẫu 06 của một đơn vị.</summary>
    [HttpGet("collective-records/head-candidates")]
    [RequirePermission(PermissionCodes.CollectiveManage)]
    public async Task<IActionResult> GetHeadCandidates([FromQuery] Guid periodId, [FromQuery] Guid? departmentId, [FromQuery] Guid? partyCellId)
    {
        var candidates = await _service.GetHeadCandidatesAsync(periodId, departmentId, partyCellId);
        return Ok(ApiResponse<List<CollectiveHeadCandidateDto>>.Ok(candidates, "Lấy danh sách người phụ trách thành công."));
    }

    /// <summary>Lấy chi tiết một hồ sơ tập thể.</summary>
    [HttpGet("collective-records/{id}")]
    [RequireAnyPermission(PermissionCodes.EvaluationRead, PermissionCodes.CollectiveManage)]
    public async Task<IActionResult> GetCollectiveRecord(Guid id)
    {
        var record = await _service.GetCollectiveRecordAsync(id, GetCurrentUserId());
        return Ok(ApiResponse<CollectiveEvaluationRecordDto>.Ok(record, "Lấy chi tiết hồ sơ tập thể thành công."));
    }

    /// <summary>Tạo hồ sơ Mẫu 06, 07 hoặc 08.</summary>
    [HttpPost("collective-records")]
    [RequirePermission(PermissionCodes.CollectiveManage)]
    public async Task<IActionResult> CreateCollectiveRecord([FromBody] SaveCollectiveEvaluationRequestDto dto)
    {
        var record = await _service.CreateCollectiveRecordAsync(GetCurrentUserId(), dto);
        return Ok(ApiResponse<CollectiveEvaluationRecordDto>.Ok(record, "Tạo hồ sơ tập thể thành công."));
    }

    /// <summary>Sửa nội dung hồ sơ tập thể.</summary>
    [HttpPut("collective-records/{id}")]
    [RequirePermission(PermissionCodes.CollectiveManage)]
    public async Task<IActionResult> UpdateCollectiveRecord(Guid id, [FromBody] SaveCollectiveEvaluationRequestDto dto)
    {
        var record = await _service.UpdateCollectiveRecordAsync(id, GetCurrentUserId(), dto);
        return Ok(ApiResponse<CollectiveEvaluationRecordDto>.Ok(record, "Đã lưu hồ sơ tập thể."));
    }

    /// <summary>Danh mục mục nhập Mẫu 07/08; có periodId thì kèm khung tiêu chí tập thể của kỳ.</summary>
    [HttpGet("collective-forms/catalog")]
    [RequireAnyPermission(PermissionCodes.EvaluationRead, PermissionCodes.CollectiveManage)]
    public async Task<IActionResult> GetCollectiveFormCatalog([FromQuery] Guid? periodId)
    {
        var catalog = await _service.GetFormCatalogAsync(periodId);
        return Ok(ApiResponse<CollectiveFormCatalogDto>.Ok(catalog, "Lấy danh mục biểu mẫu tập thể thành công."));
    }

    /// <summary>Sửa thông tin biên bản hội nghị; kết quả kiểm phiếu không đổi.</summary>
    [HttpPut("meetings/{id}")]
    [RequirePermission(PermissionCodes.MeetingManage)]
    public async Task<IActionResult> UpdateMeeting(Guid id, [FromBody] SaveEvaluationMeetingRequestDto dto)
    {
        var meeting = await _service.UpdateMeetingAsync(id, GetCurrentUserId(), dto);
        return Ok(ApiResponse<EvaluationMeetingDto>.Ok(meeting, "Đã lưu biên bản hội nghị."));
    }

    /// <summary>Xóa biên bản chưa dùng cho hồ sơ nào.</summary>
    [HttpDelete("meetings/{id}")]
    [RequirePermission(PermissionCodes.MeetingManage)]
    public async Task<IActionResult> DeleteMeeting(Guid id)
    {
        await _service.DeleteMeetingAsync(id, GetCurrentUserId());
        return Ok(ApiResponse.Ok("Đã xóa biên bản hội nghị."));
    }

    /// <summary>Biên bản chọn được cho một hồ sơ ở bước đề xuất của tập thể hoặc quyết định.</summary>
    [HttpGet("records/{recordId:guid}/meetings")]
    [RequireAnyPermission(PermissionCodes.EvaluationCollectiveRecord, PermissionCodes.EvaluationUnitReview, PermissionCodes.EvaluationDecide,
        PermissionCodes.MeetingRead, PermissionCodes.MeetingManage)]
    public async Task<IActionResult> GetRecordMeetings(Guid recordId, [FromQuery] string? stage)
    {
        var meetings = await _service.GetMeetingsForRecordAsync(recordId, stage);
        return Ok(ApiResponse<List<EvaluationMeetingDto>>.Ok(meetings, "Lấy biên bản hội nghị thành công."));
    }

    /// <summary>Lấy biên bản hội nghị trong một kỳ.</summary>
    [HttpGet("meetings")]
    [RequireAnyPermission(PermissionCodes.MeetingRead, PermissionCodes.MeetingManage, PermissionCodes.EvaluationCollectiveRecord, PermissionCodes.EvaluationUnitReview)]
    public async Task<IActionResult> GetMeetings([FromQuery] Guid periodId, [FromQuery] Guid? partyCellId)
    {
        var meetings = await _service.GetMeetingsAsync(periodId, GetCurrentUserId(), partyCellId);
        return Ok(ApiResponse<List<EvaluationMeetingDto>>.Ok(meetings, "Lấy biên bản hội nghị thành công."));
    }

    /// <summary>Lấy chi tiết biên bản hội nghị.</summary>
    [HttpGet("meetings/{id}")]
    [RequireAnyPermission(PermissionCodes.MeetingRead, PermissionCodes.MeetingManage)]
    public async Task<IActionResult> GetMeeting(Guid id)
    {
        var meeting = await _service.GetMeetingAsync(id, GetCurrentUserId());
        return Ok(ApiResponse<EvaluationMeetingDto>.Ok(meeting, "Lấy chi tiết biên bản hội nghị thành công."));
    }

    /// <summary>Tạo biên bản Mẫu 12 hoặc Mẫu 13.</summary>
    [HttpPost("meetings")]
    [RequirePermission(PermissionCodes.MeetingManage)]
    public async Task<IActionResult> CreateMeeting([FromBody] SaveEvaluationMeetingRequestDto dto)
    {
        var meeting = await _service.CreateMeetingAsync(GetCurrentUserId(), dto);
        return Ok(ApiResponse<EvaluationMeetingDto>.Ok(meeting, "Tạo biên bản hội nghị thành công."));
    }

    private Guid GetCurrentUserId()
    {
        var value = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(value, out var id))
            throw new UnauthorizedAccessException("Xác định người dùng hiện tại không thành công.");
        return id;
    }
}
