using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CongTacDang.Application.Common.Exceptions;
using CongTacDang.Application.Common.Interfaces;
using CongTacDang.Application.Common.Security;
using CongTacDang.Application.DTOs;
using CongTacDang.Application.Organization;
using CongTacDang.Domain.Entities;
using CongTacDang.Domain.Enums;
using CongTacDang.Domain.Evaluation;

namespace CongTacDang.Application.Services;

/// <summary>
/// Quản lý kỳ đánh giá (<c>period.manage</c>). Cấu hình chỉ sửa khi dự thảo, riêng thời hạn sửa được khi đang mở/khóa dữ liệu.
/// </summary>
public interface IPeriodService
{
    Task<List<EvaluationPeriodDto>> GetPeriodsAsync(CancellationToken ct = default);
    Task<EvaluationPeriodDto?> GetActivePeriodAsync(CancellationToken ct = default);
    Task<EvaluationPeriodDto> GetPeriodAsync(Guid id, CancellationToken ct = default);

    /// <summary>Quyền chọn được làm quyền thực hiện bước nội bộ.</summary>
    IReadOnlyList<StepPermissionOptionDto> GetStepPermissions();

    Task<EvaluationPeriodDto> CreatePeriodAsync(CreatePeriodDto dto, CancellationToken ct = default);
    Task<EvaluationPeriodDto> UpdatePeriodAsync(Guid id, UpdatePeriodDto dto, CancellationToken ct = default);

    /// <summary>
    /// Còn cảnh báo kẹt luồng mà không mở bắt buộc → không mở, trả kết quả kiểm tra (409).
    /// Mở bắt buộc khi còn cảnh báo → bắt buộc lý do.
    /// </summary>
    Task<OpenPeriodOutcome> OpenAsync(Guid id, PeriodTransitionDto dto, CancellationToken ct = default);
    Task<EvaluationPeriodDto> LockAsync(Guid id, PeriodTransitionDto dto, CancellationToken ct = default);
    Task<EvaluationPeriodDto> UnlockAsync(Guid id, PeriodTransitionDto dto, CancellationToken ct = default);
    Task<EvaluationPeriodDto> CloseAsync(Guid id, PeriodTransitionDto dto, CancellationToken ct = default);

    /// <summary>
    /// Mỗi hồ sơ chưa công bố, mỗi bước còn phía trước phải có ít nhất một tài khoản đang hoạt động (không phải chủ hồ sơ,
    /// trừ bước của chủ hồ sơ) có quyền thực hiện trong phạm vi bao trùm hồ sơ.
    /// </summary>
    Task<PeriodReadinessDto> GetReadinessAsync(Guid periodId, CancellationToken ct = default);

    Task<List<PeriodParticipantDto>> GetParticipantsAsync(Guid periodId, CancellationToken ct = default);
    Task<List<ParticipantCandidateDto>> GetCandidatesAsync(Guid periodId, Guid? departmentId, Guid? partyCellId, string? query, CancellationToken ct = default);
    Task<AddParticipantsResultDto> AddParticipantsAsync(Guid periodId, AddParticipantsDto dto, CancellationToken ct = default);

    Task RemoveParticipantAsync(Guid periodId, Guid recordId, uint? version, CancellationToken ct = default);
    Task<PeriodParticipantDto> UpdateSnapshotAsync(Guid periodId, Guid recordId, UpdateSnapshotDto dto, CancellationToken ct = default);

    /// <summary>Bắt buộc lý do; chỉ khi hồ sơ chưa qua bước bị ảnh hưởng.</summary>
    Task<PeriodParticipantDto> ChangeProfileAsync(Guid periodId, Guid recordId, ChangeProfileDto dto, CancellationToken ct = default);

    /// <summary>Hồ sơ không đổi được thì liệt kê lý do, các hồ sơ còn lại vẫn đổi.</summary>
    Task<BulkChangeProfileResultDto> BulkChangeProfileAsync(Guid periodId, BulkChangeProfileDto dto, CancellationToken ct = default);
}

public sealed class PeriodService : IPeriodService
{
    private const int MaxReasonLength = 1000;

    private readonly IEvaluationWorkflowRepository _repo;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IAuthorizationGuard _guard;
    private readonly ICurrentUserService _currentUser;
    private readonly IPermissionResolver _permissions;
    private readonly ICriteriaSetRepository _criteriaSets;
    private readonly IHolidayRepository _holidays;
    private readonly IPositionRepository? _positions;

    public PeriodService(
        IEvaluationWorkflowRepository repo,
        IUnitOfWork unitOfWork,
        IAuthorizationGuard guard,
        ICurrentUserService currentUser,
        IPermissionResolver permissions,
        ICriteriaSetRepository criteriaSets,
        IHolidayRepository holidays,
        IPositionRepository? positions = null)
    {
        _positions = positions;
        _repo = repo;
        _unitOfWork = unitOfWork;
        _guard = guard;
        _currentUser = currentUser;
        _permissions = permissions;
        _criteriaSets = criteriaSets;
        _holidays = holidays;
    }

    #region Đọc

    /// <inheritdoc />
    public async Task<List<EvaluationPeriodDto>> GetPeriodsAsync(CancellationToken ct = default)
    {
        var periods = await _repo.ListPeriodsAsync(ct);
        var counts = await _repo.CountRecordsByPeriodAsync(ct);
        var active = EvaluationMapping.ActivePeriod(periods)?.Id;
        return periods.Select(p => EvaluationMapping.ToPeriodDto(p, counts.GetValueOrDefault(p.Id), active)).ToList();
    }

    /// <inheritdoc />
    public async Task<EvaluationPeriodDto?> GetActivePeriodAsync(CancellationToken ct = default)
    {
        var periods = await _repo.ListPeriodsAsync(ct);
        var active = EvaluationMapping.ActivePeriod(periods);
        if (active == null)
            return null;
        var counts = await _repo.CountRecordsByPeriodAsync(ct);
        return EvaluationMapping.ToPeriodDto(active, counts.GetValueOrDefault(active.Id), active.Id);
    }

    /// <inheritdoc />
    public async Task<EvaluationPeriodDto> GetPeriodAsync(Guid id, CancellationToken ct = default)
    {
        var periods = await _repo.ListPeriodsAsync(ct);
        var period = periods.FirstOrDefault(p => p.Id == id)
            ?? throw new NotFoundException("Không tìm thấy kỳ đánh giá.");
        var counts = await _repo.CountRecordsByPeriodAsync(ct);
        return EvaluationMapping.ToPeriodDto(period, counts.GetValueOrDefault(id), EvaluationMapping.ActivePeriod(periods)?.Id);
    }

    /// <inheritdoc />
    public IReadOnlyList<StepPermissionOptionDto> GetStepPermissions() =>
        WorkflowActions.AssignableStepPermissions()
            .Select(d => new StepPermissionOptionDto { Code = d.Code, Name = d.Name, Description = d.Description })
            .ToList();

    #endregion

    #region Tạo, sửa, chuyển trạng thái

    /// <inheritdoc />
    public async Task<EvaluationPeriodDto> CreatePeriodAsync(CreatePeriodDto dto, CancellationToken ct = default)
    {
        EnsureManage();
        ArgumentNullException.ThrowIfNull(dto);
        var name = dto.Name?.Trim();
        if (string.IsNullOrWhiteSpace(name))
            throw new ValidationException("Tên kỳ đánh giá không được để trống.");
        if (name.Length > 200)
            throw new ValidationException("Tên kỳ đánh giá không được dài quá 200 ký tự.");
        if (dto.Quarter is < 1 or > 4)
            throw new ValidationException("Quý phải từ 1 đến 4.");
        if (dto.Year is < 2000 or > 2100)
            throw new ValidationException("Năm đánh giá không hợp lệ.");
        if (dto.EndDate < dto.StartDate)
            throw new ValidationException("Ngày kết thúc phải sau ngày bắt đầu.");
        var duplicate = (await _repo.ListPeriodsAsync(ct)).FirstOrDefault(p => p.Year == dto.Year && (int)p.Quarter == dto.Quarter);
        if (duplicate != null)
            throw new ConflictException($"Đã có kỳ \"{duplicate.Name}\" cho quý {dto.Quarter}/{dto.Year}. Mỗi quý chỉ có một kỳ đánh giá; "
                + "hãy bổ sung người được đánh giá vào kỳ đó thay vì tạo kỳ mới.");

        if (dto.CriteriaSetId is not { } setId || setId == Guid.Empty)
            throw new ValidationException("Hãy chọn bộ tiêu chí cho kỳ.");
        var set = await LoadPublishedSetAsync(setId, ct);

        // Kỳ mới có sẵn thời hạn theo quy tắc mặc định; người quản lý sửa ngày khi cần.
        var settings = PeriodSettings.Default().ApplyDeadlineRules(dto.Year, dto.Quarter, await ListHolidaysAsync(dto.Year, dto.Quarter, ct));

        // Bước đăng ký, duyệt sản phẩm theo mẫu tự chấm của bộ tiêu chí.
        var now = DateTime.UtcNow;
        var period = new EvaluationPeriod
        {
            Id = Guid.NewGuid(),
            Year = dto.Year,
            Quarter = (EvaluationQuarter)dto.Quarter,
            Name = name,
            StartDate = DateTime.SpecifyKind(dto.StartDate, DateTimeKind.Utc),
            EndDate = DateTime.SpecifyKind(dto.EndDate, DateTimeKind.Utc),
            Status = PeriodStatus.Draft,
            Settings = settings.ToJson(),
            CreatedAt = now
        };
        AttachCriteria(period, set, now);

        _repo.AddPeriod(period);
        await _unitOfWork.SaveChangesAsync(ct);
        return await GetPeriodAsync(period.Id, ct);
    }

    /// <inheritdoc />
    public async Task<EvaluationPeriodDto> UpdatePeriodAsync(Guid id, UpdatePeriodDto dto, CancellationToken ct = default)
    {
        EnsureManage();
        ArgumentNullException.ThrowIfNull(dto);
        var period = await LoadForWriteAsync(id, dto.Version, ct);
        if (period.Status == PeriodStatus.Closed)
            throw new ConflictException("Kỳ đánh giá đã đóng, không sửa được cấu hình.");

        var current = ReadSettings(period);
        if (dto.CriteriaSetId.HasValue && dto.CriteriaSetId.Value != period.CriteriaSetId)
        {
            if (period.Status != PeriodStatus.Draft)
                throw new ConflictException("Kỳ đã mở: không đổi được bộ tiêu chí (bộ tiêu chí đã được chụp vào kỳ khi mở).");
            var set = await LoadPublishedSetAsync(dto.CriteriaSetId.Value, ct);
            AttachCriteria(period, set, DateTime.UtcNow);
        }

        var settingsChanged = false;
        if (dto.Settings != null)
        {
            var next = dto.Settings.Normalize();
            if (dto.ApplyDeadlineRules)
                next.ApplyDeadlineRules(period.Year, (int)period.Quarter, await ListHolidaysAsync(period.Year, (int)period.Quarter, ct));
            var errors = ValidateSettings(next);
            if (errors.Count > 0)
                throw new ValidationException("Cấu hình kỳ chưa hợp lệ: " + string.Join(" ", errors));

            if (period.Status != PeriodStatus.Draft && !next.DiffersOnlyInDeadlines(current))
                throw new ConflictException("Kỳ đã mở: chỉ được sửa thời hạn các bước. Diện quyết định, chế độ và quyền thực hiện bước "
                    + "chỉ sửa được khi kỳ còn dự thảo.");

            settingsChanged = next.ToJson() != current.ToJson();
            if (settingsChanged && period.Status == PeriodStatus.Draft)
                await EnsureProfilesInUseKeptAsync(period.Id, next, ct);
            period.Settings = next.ToJson();
        }

        if (dto.Name != null || dto.StartDate.HasValue || dto.EndDate.HasValue)
        {
            if (period.Status != PeriodStatus.Draft)
                throw new ConflictException("Kỳ đã mở: không sửa được tên và thời gian kỳ, chỉ sửa được thời hạn các bước.");
            if (dto.Name != null)
            {
                var name = dto.Name.Trim();
                if (name.Length == 0 || name.Length > 200)
                    throw new ValidationException("Tên kỳ đánh giá phải có từ 1 đến 200 ký tự.");
                period.Name = name;
            }
            if (dto.StartDate.HasValue)
                period.StartDate = DateTime.SpecifyKind(dto.StartDate.Value, DateTimeKind.Utc);
            if (dto.EndDate.HasValue)
                period.EndDate = DateTime.SpecifyKind(dto.EndDate.Value, DateTimeKind.Utc);
            if (period.EndDate < period.StartDate)
                throw new ValidationException("Ngày kết thúc phải sau ngày bắt đầu.");
        }

        // Đổi cấu hình bước khi dự thảo → tính lại trạng thái đầu của hồ sơ.
        if (settingsChanged && period.Status == PeriodStatus.Draft)
            await RecalculateInitialStatusAsync(period, ct);

        _unitOfWork.SetOriginalVersion(period, dto.Version);
        await _unitOfWork.SaveChangesAsync(ct);
        return await GetPeriodAsync(period.Id, ct);
    }

    /// <summary>Diện quyết định đang được hồ sơ dùng thì không xóa được (chuyển hồ sơ sang diện quyết định khác trước).</summary>
    private async Task EnsureProfilesInUseKeptAsync(Guid periodId, PeriodSettings next, CancellationToken ct)
    {
        var missing = (await _repo.ListRecordsAsync(periodId, ct))
            .Where(r => !string.IsNullOrEmpty(r.WorkflowProfileCode) && next.FindProfile(r.WorkflowProfileCode) == null)
            .GroupBy(r => r.WorkflowProfileCode)
            .Select(g => $"\"{g.Key}\" ({g.Count()} hồ sơ)")
            .ToList();
        if (missing.Count > 0)
        {
            throw new ConflictException("Xóa diện quyết định không thành công: đang được dùng bởi " + string.Join(", ", missing)
                + ". Hãy chuyển các hồ sơ đó sang diện quyết định khác trước.");
        }
    }

    /// <inheritdoc />
    public async Task<OpenPeriodOutcome> OpenAsync(Guid id, PeriodTransitionDto dto, CancellationToken ct = default)
    {
        EnsureManage();
        var period = await LoadForWriteAsync(id, dto?.Version, ct);
        if (period.Status != PeriodStatus.Draft)
            throw new ConflictException($"Kỳ đang ở trạng thái \"{WorkflowSteps.PeriodStatusDisplayName(period.Status)}\", chỉ mở được kỳ dự thảo.");

        var settings = ReadSettings(period);
        if (period.CriteriaSetId is not { } setId)
            throw new ValidationException("Kỳ chưa chọn bộ tiêu chí nên chưa mở được. Hãy chọn một bộ tiêu chí đã xuất bản trong cấu hình kỳ.");
        var set = await _criteriaSets.FindAsync(setId, ct);
        if (set == null || set.Status != CriteriaSetStatus.Published)
            throw new ConflictException("Bộ tiêu chí đã chọn không còn ở trạng thái \"Đã xuất bản\" (đã lưu trữ hoặc bị xóa). Hãy chọn bộ tiêu chí khác cho kỳ.");
        var criteriaErrors = set.GetContent().Validate();
        if (criteriaErrors.Count > 0)
            throw new ValidationException($"Bộ tiêu chí \"{set.Name}\" chưa hợp lệ: " + string.Join(" ", criteriaErrors));
        var errors = ValidateSettings(settings);
        if (errors.Count > 0)
            throw new ValidationException("Cấu hình kỳ chưa hợp lệ, chưa mở được kỳ: " + string.Join(" ", errors));

        // Một transaction: lỗi kiểm tra hoặc chỉ trả cảnh báo (chưa mở) thì bỏ cả phần đồng bộ ảnh chụp và lịch sử,
        // không để lại thay đổi dở dang.
        OpenPeriodOutcome? outcome = null;
        try
        {
            await _unitOfWork.ExecuteInTransactionAsync(async () =>
            {
                outcome = await OpenInTransactionAsync(period, settings, set, dto, ct);
                if (outcome.Period == null)
                    throw new OpenAbortedException();
            }, ct);
        }
        catch (OpenAbortedException)
        {
            // Chỉ có cảnh báo: transaction đã hủy.
        }
        return outcome!;
    }

    /// <summary>Hủy transaction mở kỳ khi chỉ trả cảnh báo (không phải lỗi).</summary>
    private sealed class OpenAbortedException : Exception
    {
    }

    private async Task<OpenPeriodOutcome> OpenInTransactionAsync(
        EvaluationPeriod period, PeriodSettings settings, CriteriaSet set, PeriodTransitionDto? dto, CancellationToken ct)
    {
        // Ảnh chụp theo hồ sơ cán bộ tại thời điểm mở kỳ (trừ hồ sơ đã sửa tay).
        if (await StageDraftSnapshotSyncAsync(period, settings, ct) > 0)
            await _unitOfWork.SaveChangesAsync(ct);

        var records = await _repo.ListRecordsAsync(period.Id, ct);
        if (records.Count == 0)
            throw new ValidationException("Kỳ chưa có người được đánh giá nên chưa mở được. Hãy thêm danh sách người được đánh giá trước khi mở kỳ.");

        // Chụp nguyên bộ vào kỳ (bất biến cho kỳ này).
        AttachCriteria(period, set, DateTime.UtcNow);

        // Khung tỷ trọng sai là lỗi dữ liệu, không phải cảnh báo: "mở bắt buộc" không bỏ qua được. Hồ sơ Chưa xếp loại không chấm nên bỏ qua.
        var frameErrors = WeightFrameErrors(ReadCriteria(period),
            records.Where(r => r.Status != RecordStatus.Published && !r.IsMarkedNotRated()));
        if (frameErrors.Count > 0)
        {
            var criteria = ReadCriteria(period)!;
            throw new ValidationException($"Mở kỳ không thành công: khung tỷ trọng A-B-C-D của {frameErrors.Count} hồ sơ không có trong bộ tiêu chí "
                + $"\"{criteria.Name}\" (có: {FrameList(criteria)}) — " + string.Join("; ", frameErrors)
                + ". Hãy sửa khung của hồ sơ trong danh sách người được đánh giá.");
        }

        var readiness = await BuildReadinessAsync(period, ct);
        var reason = dto?.Reason?.Trim();
        if (!readiness.Ready)
        {
            if (dto?.Force != true)
                return new OpenPeriodOutcome { Readiness = readiness };
            if (string.IsNullOrWhiteSpace(reason))
                throw new ValidationException("Mở kỳ bắt buộc khi còn cảnh báo thiếu người thực hiện: hãy nhập lý do.");
            reason = $"Mở kỳ bắt buộc khi còn {readiness.Issues.Count} cảnh báo thiếu người thực hiện. Lý do: {reason}";
            if (reason.Length > MaxReasonLength)
                reason = reason[..MaxReasonLength];
        }

        await RecalculateInitialStatusAsync(period, ct);
        return new OpenPeriodOutcome { Period = await TransitionAsync(period, PeriodStatus.Open, reason, dto?.Version, ct) };
    }

    /// <inheritdoc />
    public async Task<EvaluationPeriodDto> LockAsync(Guid id, PeriodTransitionDto dto, CancellationToken ct = default)
    {
        EnsureManage();
        var period = await LoadForWriteAsync(id, dto?.Version, ct);
        if (period.Status != PeriodStatus.Open)
            throw new ConflictException($"Kỳ đang ở trạng thái \"{WorkflowSteps.PeriodStatusDisplayName(period.Status)}\", chỉ khóa dữ liệu được kỳ đang mở.");
        return await TransitionAsync(period, PeriodStatus.Locked, dto?.Reason, dto?.Version, ct);
    }

    /// <inheritdoc />
    public async Task<EvaluationPeriodDto> UnlockAsync(Guid id, PeriodTransitionDto dto, CancellationToken ct = default)
    {
        EnsureManage();
        var period = await LoadForWriteAsync(id, dto?.Version, ct);
        if (period.Status != PeriodStatus.Locked)
            throw new ConflictException($"Kỳ đang ở trạng thái \"{WorkflowSteps.PeriodStatusDisplayName(period.Status)}\", chỉ mở lại được kỳ đang khóa dữ liệu.");
        if (string.IsNullOrWhiteSpace(dto?.Reason))
            throw new ValidationException("Hãy nhập lý do mở lại kỳ (chuyển từ \"Khóa dữ liệu\" về \"Đang mở\").");
        return await TransitionAsync(period, PeriodStatus.Open, dto.Reason, dto.Version, ct);
    }

    /// <inheritdoc />
    public async Task<EvaluationPeriodDto> CloseAsync(Guid id, PeriodTransitionDto dto, CancellationToken ct = default)
    {
        EnsureManage();
        var period = await LoadForWriteAsync(id, dto?.Version, ct);
        if (period.Status is not (PeriodStatus.Open or PeriodStatus.Locked))
            throw new ConflictException($"Kỳ đang ở trạng thái \"{WorkflowSteps.PeriodStatusDisplayName(period.Status)}\", chỉ đóng được kỳ đang mở hoặc khóa dữ liệu.");

        var records = await _repo.ListRecordsAsync(period.Id, ct);
        var pending = records.Count(r => r.Status != RecordStatus.Published);
        if (pending > 0)
            throw new ConflictException($"Đóng kỳ không thành công: còn {pending} hồ sơ chưa công bố.");
        return await TransitionAsync(period, PeriodStatus.Closed, dto?.Reason, dto?.Version, ct);
    }

    private async Task<EvaluationPeriodDto> TransitionAsync(EvaluationPeriod period, PeriodStatus next, string? reason, uint? version, CancellationToken ct)
    {
        var clean = reason?.Trim();
        if (clean is { Length: > MaxReasonLength })
            throw new ValidationException($"Lý do không được dài quá {MaxReasonLength} ký tự.");
        period.Status = next;
        period.StatusReason = string.IsNullOrEmpty(clean) ? null : clean;
        period.StatusChangedAt = DateTime.UtcNow;
        period.StatusChangedBy = _currentUser.UserId;
        _unitOfWork.SetOriginalVersion(period, version);
        await _unitOfWork.SaveChangesAsync(ct);
        return await GetPeriodAsync(period.Id, ct);
    }

    /// <summary>Hồ sơ còn ở trạng thái đầu → đặt theo bước áp dụng đầu tiên của diện quyết định.</summary>
    private async Task RecalculateInitialStatusAsync(EvaluationPeriod period, CancellationToken ct)
    {
        var settings = ReadSettings(period);
        var initialStates = new[]
        {
            RecordStatus.AwaitingRegistration, RecordStatus.AwaitingUnitSubmit, RecordStatus.AwaitingTaskReview,
            RecordStatus.AwaitingTaskApproval, RecordStatus.AwaitingSelfScore
        };
        foreach (var record in await _repo.ListRecordsForUpdateAsync(period.Id, ct))
        {
            var profile = EvaluationMapping.ProfileOf(settings, record);
            var initial = RecordStateMachine.Initial(profile.ActiveSteps());
            if (record.Status == initial || !initialStates.Contains(record.Status) || record.SelfScoredAt.HasValue
                || record.Tasks.Any(t => !t.IsDeleted))
                continue;

            _repo.AddHistory(await NewHistoryAsync(record, record.Status, initial, WorkflowAction.Recalculate, null,
                "Tính lại bước đầu theo cấu hình kỳ.", ct));
            record.Status = initial;
        }
    }

    #endregion

    #region Kiểm tra kẹt luồng

    /// <inheritdoc />
    public async Task<PeriodReadinessDto> GetReadinessAsync(Guid periodId, CancellationToken ct = default)
    {
        EnsureManage();
        var period = await _repo.FindPeriodAsync(periodId, ct)
            ?? throw new NotFoundException("Không tìm thấy kỳ đánh giá.");
        return await BuildReadinessAsync(period, ct);
    }

    private async Task<PeriodReadinessDto> BuildReadinessAsync(EvaluationPeriod period, CancellationToken ct)
    {
        var settings = ReadSettings(period);
        var records = (await _repo.ListRecordsAsync(period.Id, ct)).Where(r => r.Status != RecordStatus.Published).ToList();
        await OverlayDraftSnapshotsAsync(period, settings, records, ct);
        var result = new PeriodReadinessDto { PeriodId = period.Id, CheckedRecords = records.Count };
        if (records.Count == 0)
        {
            result.Ready = true;
            return result;
        }

        var pending = records.SelectMany(record =>
        {
            var profile = EvaluationMapping.ProfileOf(settings, record);
            var current = WorkflowSteps.StepOf(record.Status) is { } step ? WorkflowSteps.IndexOf(step) : int.MaxValue;
            return WorkflowSteps.Ordered
                .Where(s => WorkflowSteps.IndexOf(s) >= current)
                .Select(s => (record, profile, step: s, action: WorkflowActions.AdvanceOf(s, profile)))
                .Where(x => x.action != null)
                .Select(x => (x.record, x.profile, x.step, x.action, permission: WorkflowActions.PermissionFor(x.action!, x.profile)));
        }).ToList();

        // Cổng bắt buộc cần người lập và người xác nhận/chốt khác nhau, không phải chủ hồ sơ. Hồ sơ Chưa xếp loại không qua cổng.
        var gateChecks = records.Where(r => !r.IsMarkedNotRated()).SelectMany(record =>
        {
            var profile = EvaluationMapping.ProfileOf(settings, record);
            var list = new List<(EvaluationRecord Record, WorkflowProfile Profile, string Prepare, string Approve)>();
            if (profile.GateModeOf(WorkflowGates.Calibration) == GateMode.Required)
                list.Add((record, profile, PermissionCodes.EvaluationCalibrationManage, PermissionCodes.EvaluationCalibrationConclude));
            if (profile.GateModeOf(WorkflowGates.Control) == GateMode.Required)
                list.Add((record, profile, PermissionCodes.EvaluationControlPerform, PermissionCodes.EvaluationControlConfirm));
            return list;
        }).ToList();

        // Biên bản họp tập thể bắt buộc ở bước 3a: phải có người lập được biên bản trong phạm vi hồ sơ (kể cả chủ hồ sơ).
        var minutesIndex = WorkflowSteps.IndexOf(WorkflowStep.B3A_COLLECTIVE);
        var minutesChecks = records.Where(r => !r.IsMarkedNotRated()
                && (WorkflowSteps.StepOf(r.Status) is not { } step || WorkflowSteps.IndexOf(step) <= minutesIndex))
            .Select(r => (Record: r, Profile: EvaluationMapping.ProfileOf(settings, r)))
            .Where(x => x.Profile.Mode(WorkflowStep.B3A_COLLECTIVE) == StepMode.Internal
                && x.Profile.GateModeOf(WorkflowGates.Minutes) == GateMode.Required)
            .ToList();

        var codes = pending.Select(x => x.permission).Concat(gateChecks.SelectMany(g => new[] { g.Prepare, g.Approve }))
            .Concat(minutesChecks.Count > 0 ? new[] { PermissionCodes.MeetingManage } : Array.Empty<string>())
            .Where(c => c != PermissionCodes.EvaluationSelf).Distinct().ToList();
        var candidateIds = codes.Count == 0
            ? new List<Guid>()
            : await _repo.ListActiveUserIdsWithAnyPermissionAsync(codes, DateTime.UtcNow, ct);
        var effective = new Dictionary<Guid, EffectivePermissions>();
        foreach (var userId in candidateIds.Concat(records.Select(r => r.MemberId)).Distinct())
            effective[userId] = await _permissions.GetAsync(userId, ct);

        var roleNames = await _repo.GetRoleNamesByPermissionAsync(codes, ct);
        // Bước chỉ có đúng một người làm được: người đó vắng, hoặc chính họ được đánh giá, là hồ sơ kẹt.
        var singles = new Dictionary<(string Step, string Scope, Guid UserId), int>();
        OrgPaths? paths = null;

        foreach (var (record, profile, step, _, permission) in pending)
        {
            var target = AccessTarget.ForRecord(record);
            bool covered;
            if (permission == PermissionCodes.EvaluationSelf)
            {
                covered = effective.TryGetValue(record.MemberId, out var own) && AuthorizationGuard.Evaluate(own, permission, target);
            }
            else if (step == WorkflowStep.B1_UNIT_SUBMIT && profile.Mode(step) == StepMode.Internal
                && StepPerformerRule.OwnerIsNearest(
                    candidateIds.Append(record.MemberId).Distinct().Select(u => effective[u]), permission,
                    target with { RequireAllUnits = false }, paths ??= _positions != null ? await _positions.GetOrgPathsAsync(ct) : null))
            {
                // Chủ hồ sơ là Trưởng đơn vị: bước tự bỏ qua khi hồ sơ tới.
                covered = true;
            }
            else
            {
                var performers = candidateIds.Where(userId => AuthorizationGuard.Evaluate(effective[userId], permission, target)).ToList();
                covered = performers.Any(userId => userId != record.MemberId);
                if (performers.Count == 1 && performers[0] != record.MemberId)
                {
                    var key = (profile.StepDisplayName(step), ScopeName(record), performers[0]);
                    singles[key] = singles.GetValueOrDefault(key) + 1;
                }
            }
            if (covered)
                continue;

            var mode = profile.Mode(step);
            var scope = ScopeText(record);
            var permissionName = PermissionCodes.DisplayName(permission);
            var fullName = record.Member?.FullName ?? string.Empty;
            var message = permission == PermissionCodes.EvaluationSelf
                ? $"Hồ sơ của {fullName} ({profile.Name}) sẽ kẹt ở bước \"{profile.StepDisplayName(step)}\" vì tài khoản của chủ hồ sơ "
                  + $"không hoạt động hoặc không có quyền \"{permissionName}\". Hãy kiểm tra tài khoản và vai trò của người này."
                : $"Hồ sơ của {fullName} ({profile.Name}) sẽ kẹt ở bước \"{profile.StepDisplayName(step)}\""
                  + (mode == StepMode.External ? " (do cấp trên thực hiện)" : string.Empty)
                  + $" vì không có tài khoản đang hoạt động nào (ngoài chủ hồ sơ) có quyền \"{permissionName}\" trong phạm vi {scope}. "
                  + "Hãy gán vai trò có quyền này hoặc sửa cấu hình bước của diện quyết định.";
            result.Issues.Add(new ReadinessIssueDto
            {
                RecordId = record.Id,
                MemberId = record.MemberId,
                FullName = fullName,
                WorkflowProfileCode = profile.Code,
                WorkflowProfileName = profile.Name,
                Step = WorkflowSteps.Code(step),
                StepName = profile.StepDisplayName(step),
                Mode = mode.ToString(),
                Permission = permission,
                PermissionName = permissionName,
                RoleNames = roleNames.GetValueOrDefault(permission) ?? new List<string>(),
                Scope = scope,
                ScopeName = permission == PermissionCodes.EvaluationSelf ? string.Empty : ScopeName(record),
                DepartmentId = record.DepartmentId,
                PartyCellId = record.PartyCellId,
                Message = message
            });
        }

        foreach (var (record, profile, prepare, approve) in gateChecks)
        {
            var target = AccessTarget.ForRecord(record);
            var preparers = candidateIds.Where(u => u != record.MemberId && AuthorizationGuard.Evaluate(effective[u], prepare, target)).ToList();
            var approvers = candidateIds.Where(u => u != record.MemberId && AuthorizationGuard.Evaluate(effective[u], approve, target)).ToList();
            if (ApprovalGatePolicy.HasDistinctPair(preparers, approvers))
                continue;

            var missingPermission = preparers.Count == 0 ? prepare : approve;
            var permissionName = PermissionCodes.DisplayName(missingPermission);
            var fullName = record.Member?.FullName ?? string.Empty;
            var gateName = prepare == PermissionCodes.EvaluationControlPerform
                ? WorkflowGates.DisplayName(WorkflowGates.Control)
                : WorkflowGates.DisplayName(WorkflowGates.Calibration);
            result.Issues.Add(new ReadinessIssueDto
            {
                RecordId = record.Id,
                MemberId = record.MemberId,
                FullName = fullName,
                WorkflowProfileCode = profile.Code,
                WorkflowProfileName = profile.Name,
                Step = WorkflowSteps.Code(WorkflowStep.B4_DECISION),
                StepName = WorkflowSteps.DisplayName(WorkflowStep.B4_DECISION),
                Mode = profile.Mode(WorkflowStep.B4_DECISION).ToString(),
                Permission = missingPermission,
                PermissionName = permissionName,
                RoleNames = roleNames.GetValueOrDefault(missingPermission) ?? new List<string>(),
                Scope = ScopeText(record),
                ScopeName = ScopeName(record),
                DepartmentId = record.DepartmentId,
                PartyCellId = record.PartyCellId,
                Message = $"Hồ sơ của {fullName} ({profile.Name}) sẽ kẹt trước bước \"{WorkflowSteps.DisplayName(WorkflowStep.B4_DECISION)}\" vì cổng \"{gateName}\" bắt buộc "
                    + $"nhưng không có hai tài khoản đang hoạt động khác nhau (ngoài chủ hồ sơ) để lập và xác nhận; thiếu quyền \"{permissionName}\" trong phạm vi {ScopeText(record)}. "
                    + "Hãy gán vai trò có quyền này hoặc đổi chế độ cổng của diện quyết định."
            });
        }

        foreach (var (record, profile) in minutesChecks)
        {
            var target = AccessTarget.ForRecord(record);
            if (candidateIds.Append(record.MemberId).Distinct()
                    .Any(u => effective.TryGetValue(u, out var p) && AuthorizationGuard.Evaluate(p, PermissionCodes.MeetingManage, target)))
                continue;
            var permissionName = PermissionCodes.DisplayName(PermissionCodes.MeetingManage);
            var fullName = record.Member?.FullName ?? string.Empty;
            result.Issues.Add(new ReadinessIssueDto
            {
                RecordId = record.Id,
                MemberId = record.MemberId,
                FullName = fullName,
                WorkflowProfileCode = profile.Code,
                WorkflowProfileName = profile.Name,
                Step = WorkflowSteps.Code(WorkflowStep.B3A_COLLECTIVE),
                StepName = profile.StepDisplayName(WorkflowStep.B3A_COLLECTIVE),
                Mode = profile.Mode(WorkflowStep.B3A_COLLECTIVE).ToString(),
                Permission = PermissionCodes.MeetingManage,
                PermissionName = permissionName,
                RoleNames = roleNames.GetValueOrDefault(PermissionCodes.MeetingManage) ?? new List<string>(),
                Scope = ScopeText(record),
                ScopeName = ScopeName(record),
                DepartmentId = record.DepartmentId,
                PartyCellId = record.PartyCellId,
                Message = $"Hồ sơ của {fullName} ({profile.Name}) sẽ kẹt ở bước \"{profile.StepDisplayName(WorkflowStep.B3A_COLLECTIVE)}\" vì cổng "
                    + $"\"{WorkflowGates.DisplayName(WorkflowGates.Minutes)}\" bắt buộc nhưng không có tài khoản đang hoạt động nào có quyền "
                    + $"\"{permissionName}\" trong phạm vi {ScopeText(record)} để lập biên bản. Hãy gán vai trò có quyền này hoặc đổi chế độ cổng của diện quyết định."
            });
        }

        // Điểm A-B-C-D tính theo khung nên khung phải có trong bộ tiêu chí của kỳ.
        var criteria = ReadCriteria(period);
        if (criteria != null)
        {
            foreach (var record in records.Where(r => !r.IsMarkedNotRated() && criteria.Content.FindFrame(r.WeightFrameCode) == null))
            {
                var profile = EvaluationMapping.ProfileOf(settings, record);
                var fullName = record.Member?.FullName ?? string.Empty;
                result.Issues.Add(new ReadinessIssueDto
                {
                    RecordId = record.Id,
                    MemberId = record.MemberId,
                    FullName = fullName,
                    WorkflowProfileCode = profile.Code,
                    WorkflowProfileName = profile.Name,
                    Step = WorkflowSteps.Code(WorkflowStep.B2_SELF_SCORE),
                    StepName = WorkflowSteps.DisplayName(WorkflowStep.B2_SELF_SCORE),
                    Mode = profile.Mode(WorkflowStep.B2_SELF_SCORE).ToString(),
                    Permission = string.Empty,
                    PermissionName = string.Empty,
                    Scope = string.Empty,
                    Message = string.IsNullOrEmpty(record.WeightFrameCode)
                        ? $"Hồ sơ của {fullName} chưa có khung tỷ trọng A-B-C-D nên không tự chấm được theo Mẫu 09A. "
                          + $"Hãy chọn khung trong danh sách người được đánh giá (bộ \"{criteria.Name}\" có: {FrameList(criteria)}). Lỗi này chặn mở kỳ, kể cả mở bắt buộc."
                        : $"Khung tỷ trọng \"{record.WeightFrameCode}\" của hồ sơ {fullName} không có trong bộ tiêu chí \"{criteria.Name}\" "
                          + $"của kỳ (có: {FrameList(criteria)}). Hãy sửa khung của hồ sơ trong danh sách người được đánh giá. Lỗi này chặn mở kỳ, kể cả mở bắt buộc."
                });
            }
        }

        result.Ready = result.Issues.Count == 0;
        result.DataReview = await BuildDataReviewAsync(records, singles, settings, ct);
        return result;
    }

    /// <summary>
    /// Không chặn mở kỳ: cán bộ ghi thẳng vào Đảng bộ thay vì chi bộ, hồ sơ thiếu Phòng/Chi bộ, bước chỉ có một người làm được,
    /// diện quyết định khác gợi ý theo chức vụ.
    /// </summary>
    private async Task<List<DataReviewItemDto>> BuildDataReviewAsync(IReadOnlyCollection<EvaluationRecord> records,
        IReadOnlyDictionary<(string Step, string Scope, Guid UserId), int> singles, PeriodSettings settings, CancellationToken ct)
    {
        var items = new List<DataReviewItemDto>();
        static string NameOf(EvaluationRecord r) => r.Member?.FullName ?? r.MemberId.ToString();

        // Chỉ nhắc, không tự đổi: người quản lý kỳ có thể đã chọn diện quyết định khác có chủ đích.
        var held = await _repo.GetHeldPositionsAsync(records.Select(r => r.MemberId).Distinct().ToList(), DateTime.UtcNow, ct);
        var mismatched = new List<string>();
        foreach (var record in records.OrderBy(NameOf, StringComparer.CurrentCulture))
        {
            var suggested = PositionRules.SuggestWorkflowProfile(held.GetValueOrDefault(record.MemberId), record.ApprovalAuthority,
                code => settings.FindProfile(code) != null);
            if (suggested == null)
                continue;
            var expected = settings.FindProfile(suggested.DefaultWorkflowProfileCode)!;
            var current = EvaluationMapping.ProfileOf(settings, record);
            if (!string.Equals(current.Code, expected.Code, StringComparison.OrdinalIgnoreCase))
                mismatched.Add($"{NameOf(record)}: đang \"{current.Name}\", chức vụ {suggested.PositionName} → \"{expected.Name}\"");
        }
        if (mismatched.Count > 0)
        {
            items.Add(new DataReviewItemDto
            {
                Kind = "ProfileMismatch",
                Title = $"{mismatched.Count} hồ sơ dùng diện quyết định khác diện gợi ý theo chức vụ",
                Hint = "Nếu cần theo chức vụ, hãy đổi diện quyết định của hồ sơ trong danh sách người được đánh giá.",
                Names = mismatched
            });
        }

        var committees = await _repo.GetPartyCellIdsWithChildrenAsync(ct);
        var direct = records.Where(r => r.PartyCellId is { } cell && committees.Contains(cell)).ToList();
        if (direct.Count > 0)
        {
            items.Add(new DataReviewItemDto
            {
                Kind = "DirectInPartyCommittee",
                Title = $"{direct.Count} người đang ghi là sinh hoạt thẳng ở Đảng bộ / Đảng bộ bộ phận, không thuộc chi bộ nào",
                Hint = "Nếu họ sinh hoạt ở chi bộ, hãy sửa Tổ chức Đảng trong Người dùng — hồ sơ trong kỳ tự cập nhật khi kỳ còn dự thảo.",
                Names = direct.OrderBy(NameOf, StringComparer.CurrentCulture)
                    .Select(r => $"{NameOf(r)} ({r.PartyCell?.Name})").ToList()
            });
        }

        var missing = records.Where(r => !r.DepartmentId.HasValue || !r.PartyCellId.HasValue).ToList();
        if (missing.Count > 0)
        {
            items.Add(new DataReviewItemDto
            {
                Kind = "MissingOrg",
                Title = $"{missing.Count} hồ sơ thiếu Phòng hoặc Chi bộ",
                Hint = "Hãy bổ sung Đơn vị chính quyền / Tổ chức Đảng trong Người dùng.",
                Names = missing.OrderBy(NameOf, StringComparer.CurrentCulture)
                    .Select(r => $"{NameOf(r)} (thiếu {(!r.DepartmentId.HasValue && !r.PartyCellId.HasValue ? "Phòng và Chi bộ" : !r.DepartmentId.HasValue ? "Phòng" : "Chi bộ")})")
                    .ToList()
            });
        }

        if (singles.Count > 0)
        {
            var names = new Dictionary<Guid, string>();
            foreach (var userId in singles.Keys.Select(k => k.UserId).Distinct())
                names[userId] = await _repo.GetMemberNameAsync(userId, ct) ?? userId.ToString();
            items.Add(new DataReviewItemDto
            {
                Kind = "SinglePerformer",
                Title = $"{singles.Count} bước chỉ có một người làm được",
                Hint = "Người đó vắng thì hồ sơ phải chờ. Cân nhắc gán thêm người dự phòng nếu phù hợp (ví dụ Phó Bí thư Chi bộ).",
                Names = singles.OrderBy(x => x.Key.Scope, StringComparer.CurrentCulture).ThenBy(x => x.Key.Step, StringComparer.CurrentCulture)
                    .Select(x => $"{x.Key.Step} — {x.Key.Scope}: chỉ {names[x.Key.UserId]} ({x.Value} hồ sơ)").ToList()
            });
        }

        return items;
    }

    /// <summary>Kỳ chưa có bộ tiêu chí → rỗng.</summary>
    private static List<string> WeightFrameErrors(CriteriaSnapshot? criteria, IEnumerable<EvaluationRecord> records)
    {
        if (criteria == null)
            return new List<string>();
        return records
            .Where(r => criteria.Content.FindFrame(r.WeightFrameCode) == null)
            .OrderBy(r => r.Member?.FullName, StringComparer.CurrentCulture)
            .Select(r => $"{r.Member?.FullName ?? r.MemberId.ToString()} "
                + (string.IsNullOrEmpty(r.WeightFrameCode) ? "(chưa có khung)" : $"(khung \"{r.WeightFrameCode}\")"))
            .ToList();
    }

    private static string FrameList(CriteriaSnapshot criteria) =>
        criteria.Content.WeightFrames.Count == 0 ? "không có khung nào" : string.Join(", ", criteria.Content.WeightFrames.Select(f => f.Code));

    /// <summary>Tên ngắn của nơi cần gán.</summary>
    private static string ScopeName(EvaluationRecord record)
    {
        var parts = new[] { record.PartyCell?.Name, record.Department?.Name }.Where(n => !string.IsNullOrWhiteSpace(n)).ToList();
        return parts.Count == 0 ? "Toàn công ty" : string.Join(" / ", parts);
    }

    private static string ScopeText(EvaluationRecord record)
    {
        // Gán ở đơn vị của hồ sơ, đơn vị cấp trên hoặc Toàn công ty đều đủ.
        var parts = new List<string>();
        if (record.Department != null)
            parts.Add($"đơn vị chính quyền \"{record.Department.Name}\"");
        if (record.PartyCell != null)
            parts.Add($"tổ chức Đảng \"{record.PartyCell.Name}\"");
        return parts.Count == 0
            ? "Toàn công ty"
            : string.Join(" hoặc ", parts) + " (gán tại đơn vị đó, đơn vị cấp trên của nó hoặc Toàn công ty)";
    }

    #endregion

    #region Người được đánh giá

    /// <inheritdoc />
    public async Task<List<PeriodParticipantDto>> GetParticipantsAsync(Guid periodId, CancellationToken ct = default)
    {
        EnsureManage();
        var period = await _repo.FindPeriodAsync(periodId, ct) ?? throw new NotFoundException("Không tìm thấy kỳ đánh giá.");
        var settings = ReadSettings(period);
        var criteria = ReadCriteria(period);
        var records = await _repo.ListRecordsAsync(periodId, ct);
        await OverlayDraftSnapshotsAsync(period, settings, records, ct);
        var today = EvaluationMapping.Today(DateTime.UtcNow);
        // Cấp trên xuống: lãnh đạo Công ty, rồi từng đơn vị (Trưởng trước Phó), cuối cùng theo tên.
        var held = await _repo.GetHeldPositionsAsync(records.Select(r => r.MemberId).ToList(), DateTime.UtcNow, ct);
        return PositionRules.OrderBySeniority(records, held, await _repo.GetUnitOrderAsync(ct), r => r.MemberId, r => r.Department?.Name, r => r.Member?.FullName)
            .Select(r => WithNotRatedActions(ToParticipant(r, settings, criteria, today), r, period.Status))
            .ToList();
    }

    private PeriodParticipantDto WithNotRatedActions(PeriodParticipantDto dto, EvaluationRecord record, PeriodStatus periodStatus)
    {
        dto.CanMarkNotRated = NotRatedAccess.Can(_guard, _currentUser.UserId, record, periodStatus, mark: true);
        dto.CanUnmarkNotRated = NotRatedAccess.Can(_guard, _currentUser.UserId, record, periodStatus, mark: false);
        return dto;
    }

    /// <inheritdoc />
    public async Task<List<ParticipantCandidateDto>> GetCandidatesAsync(Guid periodId, Guid? departmentId, Guid? partyCellId, string? query, CancellationToken ct = default)
    {
        EnsureManage();
        _ = await _repo.FindPeriodAsync(periodId, ct) ?? throw new NotFoundException("Không tìm thấy kỳ đánh giá.");
        var existing = await _repo.GetParticipantIdsAsync(periodId, ct);
        var members = await _repo.SearchMembersInTreeAsync(departmentId, partyCellId, query, ct);
        var held = await _repo.GetHeldPositionsAsync(members.Select(m => m.Id).ToList(), DateTime.UtcNow, ct);
        // Cấp trên xuống: lãnh đạo Công ty, rồi từng đơn vị (Trưởng trước Phó), cuối cùng theo tên.
        members = PositionRules.OrderBySeniority(members, held, await _repo.GetUnitOrderAsync(ct), m => m.Id, m => m.DepartmentName, m => m.FullName);
        return members.Select(m => new ParticipantCandidateDto
        {
            MemberId = m.Id,
            Username = m.Username,
            FullName = m.FullName,
            DepartmentName = m.DepartmentName,
            PartyCellName = m.PartyCellName,
            PositionName = held.TryGetValue(m.Id, out var positions) && positions.Count > 0
                ? string.Join(", ", positions.OrderByDescending(p => p.IsPrimary).Select(p => p.PositionName).Distinct())
                : null,
            InScope = PositionRules.IsEvaluable(held.GetValueOrDefault(m.Id)),
            AlreadyAdded = existing.Contains(m.Id)
        }).ToList();
    }

    /// <inheritdoc />
    public async Task<AddParticipantsResultDto> AddParticipantsAsync(Guid periodId, AddParticipantsDto dto, CancellationToken ct = default)
    {
        EnsureManage();
        ArgumentNullException.ThrowIfNull(dto);
        var ids = new HashSet<Guid>(dto.MemberIds?.Where(id => id != Guid.Empty) ?? Enumerable.Empty<Guid>());
        var sources = new List<string>();
        if (ids.Count > 0)
            sources.Add("chọn tay");

        if (dto.DepartmentId.HasValue || dto.PartyCellId.HasValue)
        {
            if (dto.DepartmentId.HasValue && !await _repo.DepartmentExistsAsync(dto.DepartmentId.Value, ct))
                throw new ValidationException("Phòng/đơn vị đã chọn không tồn tại.");
            if (dto.PartyCellId.HasValue && !await _repo.PartyCellExistsAsync(dto.PartyCellId.Value, ct))
                throw new ValidationException("Chi bộ đã chọn không tồn tại.");
            // Thêm cả đơn vị chỉ lấy người thuộc diện đánh giá; người ngoài diện chọn tay nếu cần.
            var unitMembers = await _repo.SearchMembersInTreeAsync(dto.DepartmentId, dto.PartyCellId, null, ct);
            var unitHeld = await _repo.GetHeldPositionsAsync(unitMembers.Select(m => m.Id).ToList(), DateTime.UtcNow, ct);
            foreach (var member in unitMembers.Where(m => PositionRules.IsEvaluable(unitHeld.GetValueOrDefault(m.Id))))
                ids.Add(member.Id);
            sources.Add(dto.DepartmentId.HasValue ? "theo Phòng" : "theo Chi bộ");
        }

        if (ids.Count == 0)
            throw new ValidationException("Hãy chọn cán bộ hoặc Phòng/Chi bộ cần thêm vào danh sách được đánh giá.");

        var profileCode = dto.WorkflowProfileCode?.Trim();
        var profiles = string.IsNullOrEmpty(profileCode) ? null : ids.ToDictionary(id => id, _ => profileCode);
        var result = await StageParticipantsAsync(periodId, ids, string.Join(", ", sources), ct, profiles);
        await _unitOfWork.SaveChangesAsync(ct);
        return result;
    }

    /// <summary>
    /// <b>Không lưu</b> (người gọi lưu). <paramref name="profileByMember"/>: diện quyết định chỉ định từng người
    /// (không có → mặc định theo cấp quyết định).
    /// </summary>
    private async Task<AddParticipantsResultDto> StageParticipantsAsync(Guid periodId, IReadOnlyCollection<Guid> memberIds, string source,
        CancellationToken ct, IReadOnlyDictionary<Guid, string>? profileByMember)
    {
        var period = await _repo.FindPeriodAsync(periodId, ct)
            ?? throw new NotFoundException("Không tìm thấy kỳ đánh giá.");
        if (period.Status is not (PeriodStatus.Draft or PeriodStatus.Open))
            throw new ConflictException("Chỉ thêm người được đánh giá khi kỳ còn dự thảo hoặc đang mở.");

        var settings = ReadSettings(period);
        foreach (var code in (profileByMember?.Values ?? Enumerable.Empty<string>()).Distinct())
        {
            if (settings.FindProfile(code) == null)
                throw new ValidationException($"Diện quyết định \"{code}\" không có trong cấu hình kỳ. Hãy chọn một trong: "
                    + string.Join(", ", settings.Profiles.Select(p => $"{p.Code} ({p.Name})")) + ".");
        }

        // Khung mặc định của cán bộ; chưa có → khung mặc định của bộ tiêu chí của kỳ.
        var defaultFrame = ReadCriteria(period)?.Content.Parameters.DefaultWeightFrameCode;
        var existing = await _repo.GetParticipantIdsAsync(periodId, ct);
        var members = (await _repo.GetMembersAsync(memberIds, ct)).ToDictionary(m => m.Id);
        var result = new AddParticipantsResultDto();
        var now = DateTime.UtcNow;
        var held = await _repo.GetHeldPositionsAsync(members.Keys.ToList(), now, ct);

        foreach (var id in memberIds.Distinct())
        {
            if (!members.TryGetValue(id, out var member))
            {
                result.Skipped.Add($"Không tìm thấy cán bộ (Id {id}).");
                continue;
            }
            if (!member.IsActive)
            {
                result.Skipped.Add($"{member.FullName}: tài khoản đang bị khóa.");
                continue;
            }
            if (existing.Contains(id))
            {
                result.Skipped.Add($"{member.FullName}: đã có trong danh sách được đánh giá.");
                continue;
            }

            var profile = profileByMember != null && profileByMember.TryGetValue(id, out var chosen)
                ? settings.FindProfile(chosen)!
                : PositionRules.DefaultProfile(settings, member.ApprovalAuthority, held.GetValueOrDefault(id));
            var initial = RecordStateMachine.Initial(profile.ActiveSteps());

            // Hồ sơ đã bị bỏ (xóa mềm) → khôi phục thay vì tạo mới (unique kỳ + cán bộ).
            var record = await _repo.FindRecordIncludingDeletedAsync(periodId, id, ct);
            var isNew = record == null;
            record ??= new EvaluationRecord { Id = Guid.NewGuid(), PeriodId = periodId, MemberId = id, CreatedAt = now };
            record.IsDeleted = false;
            record.DeletedAt = null;
            record.DeletedBy = null;
            record.DepartmentId = member.DepartmentId;
            record.PartyCellId = member.PartyCellId;
            record.WeightFrameCode = member.WeightFrameCode ?? defaultFrame ?? string.Empty;
            RecordWeightFrames.Clear(record);
            record.ApprovalAuthority = member.ApprovalAuthority;
            record.WorkflowProfileCode = profile.Code;
            var from = isNew ? (RecordStatus?)null : record.Status;
            record.Status = initial;
            record.UpdatedAt = now;
            if (isNew)
                _repo.AddRecord(record);

            _repo.AddHistory(await NewHistoryAsync(record, from, initial, WorkflowAction.Create, null,
                $"Thêm vào danh sách được đánh giá ({source}); Phòng: {member.DepartmentName ?? "—"}, Chi bộ: {member.PartyCellName ?? "—"}; "
                + $"diện quyết định: {profile.Name}.", ct));
            existing.Add(id);
            result.Added++;
        }

        return result;
    }

    /// <inheritdoc />
    public async Task RemoveParticipantAsync(Guid periodId, Guid recordId, uint? version, CancellationToken ct = default)
    {
        EnsureManage();
        var record = await _repo.FindRecordAsync(recordId, ct);
        if (record == null || record.PeriodId != periodId)
            throw new NotFoundException("Không tìm thấy người được đánh giá trong kỳ này.");
        if (version is null)
            throw new ValidationException("Thiếu phiên bản dữ liệu của hồ sơ. Hãy tải lại danh sách.");
        if (record.Version != version)
            throw new ConflictException("Hồ sơ đã được cập nhật sau khi bạn mở danh sách. Hãy tải lại.");

        var profile = EvaluationMapping.ProfileOf(ReadSettings(record.Period), record);
        var initial = RecordStateMachine.Initial(profile.ActiveSteps());
        var untouched = record.Status == initial && !record.SelfScoredAt.HasValue && record.Tasks.All(t => t.IsDeleted);
        if (record.Period.Status == PeriodStatus.Draft ? false : record.Period.Status != PeriodStatus.Open || !untouched)
            throw new ConflictException("Chỉ bỏ được người khỏi danh sách khi kỳ còn dự thảo, hoặc kỳ đang mở mà hồ sơ chưa có dữ liệu nào.");

        _repo.RemoveRecord(record);
        _unitOfWork.SetOriginalVersion(record, version);
        await _unitOfWork.SaveChangesAsync(ct);
    }

    /// <inheritdoc />
    public async Task<PeriodParticipantDto> UpdateSnapshotAsync(Guid periodId, Guid recordId, UpdateSnapshotDto dto, CancellationToken ct = default)
    {
        EnsureManage();
        ArgumentNullException.ThrowIfNull(dto);
        var record = await _repo.FindRecordAsync(recordId, ct);
        if (record == null || record.PeriodId != periodId)
            throw new NotFoundException("Không tìm thấy người được đánh giá trong kỳ này.");
        if (dto.Version is null)
            throw new ValidationException("Thiếu phiên bản dữ liệu của hồ sơ. Hãy tải lại danh sách.");
        if (record.Version != dto.Version)
            throw new ConflictException("Hồ sơ đã được cập nhật sau khi bạn mở danh sách. Hãy tải lại.");
        if (record.Period.Status is not (PeriodStatus.Draft or PeriodStatus.Open))
            throw new ConflictException("Chỉ sửa Phòng/Chi bộ/khung tỷ trọng/cấp quyết định khi kỳ còn dự thảo hoặc đang mở.");
        var reason = dto.Reason?.Trim();
        if (string.IsNullOrWhiteSpace(reason))
            throw new ValidationException("Hãy nhập lý do sửa thông tin của hồ sơ.");
        if (dto.DepartmentId.HasValue && !await _repo.DepartmentExistsAsync(dto.DepartmentId.Value, ct))
            throw new ValidationException("Phòng/đơn vị đã chọn không tồn tại.");
        if (dto.PartyCellId.HasValue && !await _repo.PartyCellExistsAsync(dto.PartyCellId.Value, ct))
            throw new ValidationException("Chi bộ đã chọn không tồn tại.");

        var changes = new List<string>();
        if (dto.DepartmentId != record.DepartmentId)
        {
            changes.Add("Phòng");
            record.DepartmentId = dto.DepartmentId;
        }
        if (dto.PartyCellId != record.PartyCellId)
        {
            changes.Add("Chi bộ");
            record.PartyCellId = dto.PartyCellId;
        }
        if (!string.IsNullOrWhiteSpace(dto.WeightFrameCode))
        {
            var criteria = ReadCriteria(record.Period);
            var frame = criteria?.Content.FindFrame(dto.WeightFrameCode);
            if (criteria != null && frame == null)
                throw new ValidationException($"Khung tỷ trọng \"{dto.WeightFrameCode.Trim()}\" không có trong bộ tiêu chí \"{criteria.Name}\" của kỳ "
                    + $"(có: {FrameList(criteria)}).");
            var code = frame?.Code ?? UserAccountService.NormalizeWeightFrameCode(dto.WeightFrameCode)!;
            if (!string.Equals(code, record.WeightFrameCode, StringComparison.Ordinal))
            {
                // Khung khóa sau bước tự chấm.
                if (!RecordWeightFrames.CanChangeFrame(record))
                    throw new ConflictException(RecordWeightFrames.LockedMessage);

                // Tỷ lệ đã điều chỉnh gắn với khung cũ → bỏ.
                changes.Add(RecordWeightFrames.IsAdjusted(record) ? "khung tỷ trọng (bỏ tỷ lệ A-B-C-D đã điều chỉnh)" : "khung tỷ trọng");
                record.WeightFrameCode = code;
                RecordWeightFrames.Clear(record);
                if (RescoreTasksForFrame(record, criteria) is > 0 and var rescored)
                    changes.Add($"tính lại điểm tự chấm {rescored} nhiệm vụ theo khung mới");
            }
        }
        if (!string.IsNullOrWhiteSpace(dto.ApprovalAuthority))
        {
            if (!Enum.TryParse<ApprovalAuthority>(dto.ApprovalAuthority, true, out var authority) || !Enum.IsDefined(authority))
                throw new ValidationException("Cấp quyết định không hợp lệ: chọn Đảng ủy cơ sở quyết định hoặc Cấp ủy cấp trên quyết định.");
            if (authority != record.ApprovalAuthority)
            {
                changes.Add("cấp quyết định (diện quyết định giữ nguyên — đổi riêng nếu cần)");
                record.ApprovalAuthority = authority;
            }
        }

        if (changes.Count == 0)
            throw new ValidationException("Không có thông tin nào thay đổi.");

        _repo.AddHistory(await NewHistoryAsync(record, record.Status, record.Status, WorkflowAction.EditSnapshot, reason,
            "Sửa thông tin hồ sơ: " + string.Join(", ", changes) + ".", ct));
        record.UpdatedAt = DateTime.UtcNow;
        _unitOfWork.SetOriginalVersion(record, dto.Version);
        await _unitOfWork.SaveChangesAsync(ct);

        return await ReloadParticipantAsync(periodId, recordId, ct);
    }

    /// <inheritdoc />
    public async Task<PeriodParticipantDto> ChangeProfileAsync(Guid periodId, Guid recordId, ChangeProfileDto dto, CancellationToken ct = default)
    {
        EnsureManage();
        ArgumentNullException.ThrowIfNull(dto);
        var (profileCode, reason) = ValidateProfileChangeInput(dto.WorkflowProfileCode, dto.Reason);
        var record = await _repo.FindRecordAsync(recordId, ct);
        if (record == null || record.PeriodId != periodId)
            throw new NotFoundException("Không tìm thấy người được đánh giá trong kỳ này.");
        var error = await ApplyProfileChangeAsync(record, dto.Version, profileCode, reason, ct);
        if (error != null)
            throw error;

        _unitOfWork.SetOriginalVersion(record, dto.Version);
        await _unitOfWork.SaveChangesAsync(ct);
        return await ReloadParticipantAsync(periodId, recordId, ct);
    }

    /// <inheritdoc />
    public async Task<BulkChangeProfileResultDto> BulkChangeProfileAsync(Guid periodId, BulkChangeProfileDto dto, CancellationToken ct = default)
    {
        EnsureManage();
        ArgumentNullException.ThrowIfNull(dto);
        var (profileCode, reason) = ValidateProfileChangeInput(dto.WorkflowProfileCode, dto.Reason);
        var items = (dto.Items ?? new List<ProfileChangeItemDto>()).Where(i => i.RecordId != Guid.Empty)
            .GroupBy(i => i.RecordId).Select(g => g.First()).ToList();
        if (items.Count == 0)
            throw new ValidationException("Hãy chọn ít nhất một người được đánh giá để đổi diện quyết định.");

        var result = new BulkChangeProfileResultDto();
        foreach (var item in items)
        {
            var record = await _repo.FindRecordAsync(item.RecordId, ct);
            if (record == null || record.PeriodId != periodId)
            {
                result.Skipped.Add($"Không tìm thấy hồ sơ {item.RecordId} trong kỳ này.");
                continue;
            }
            var error = await ApplyProfileChangeAsync(record, item.Version, profileCode, reason, ct);
            if (error != null)
            {
                result.Skipped.Add($"{record.Member?.FullName}: {error.Message}");
                continue;
            }
            _unitOfWork.SetOriginalVersion(record, item.Version);
            result.Updated++;
        }

        if (result.Updated > 0)
            await _unitOfWork.SaveChangesAsync(ct);
        return result;
    }

    private static (string ProfileCode, string Reason) ValidateProfileChangeInput(string? profileCode, string? reason)
    {
        var code = profileCode?.Trim();
        if (string.IsNullOrEmpty(code))
            throw new ValidationException("Hãy chọn diện quyết định mới.");
        var clean = reason?.Trim();
        if (string.IsNullOrWhiteSpace(clean))
            throw new ValidationException("Hãy nhập lý do đổi diện quyết định.");
        if (clean.Length > 2000)
            throw new ValidationException("Lý do không được dài quá 2000 ký tự.");
        return (code, clean);
    }

    /// <summary>
    /// Chỉ khi kỳ chưa đóng và hồ sơ chưa qua bước nào mà hai diện quyết định khác nhau. Trả (không ném) ngoại lệ mô tả lý do
    /// để dùng chung cho đổi hàng loạt.
    /// </summary>
    private async Task<AppException?> ApplyProfileChangeAsync(EvaluationRecord record, uint? version, string profileCode, string reason, CancellationToken ct)
    {
        if (version is null)
            return new ValidationException("Thiếu phiên bản dữ liệu của hồ sơ. Hãy tải lại danh sách.");
        if (record.Version != version)
            return new ConflictException("Hồ sơ đã được cập nhật sau khi bạn mở danh sách. Hãy tải lại.");
        if (record.Period.Status == PeriodStatus.Closed)
            return new ConflictException("Kỳ đã đóng, không đổi được diện quyết định.");

        var settings = ReadSettings(record.Period);
        var next = settings.FindProfile(profileCode);
        if (next == null)
            return new ValidationException($"Diện quyết định \"{profileCode}\" không có trong cấu hình kỳ.");
        var current = EvaluationMapping.ProfileOf(settings, record);
        if (string.Equals(current.Code, next.Code, StringComparison.Ordinal) && record.WorkflowProfileCode == next.Code)
            return new ValidationException($"Hồ sơ đang dùng diện quyết định \"{next.Name}\".");

        var differing = current.DifferingSteps(next);
        if (differing.Count > 0)
        {
            var firstAffected = differing.Min(WorkflowSteps.IndexOf);
            var position = WorkflowSteps.StepOf(record.Status) is { } step ? WorkflowSteps.IndexOf(step) : int.MaxValue;
            if (position > firstAffected)
            {
                var affected = WorkflowSteps.Ordered[firstAffected];
                return new ConflictException(
                    $"Hồ sơ đang ở bước \"{WorkflowSteps.StatusDisplayName(record.Status)}\", đã qua bước \"{WorkflowSteps.DisplayName(affected)}\" "
                    + $"mà diện quyết định \"{next.Name}\" cấu hình khác — không đổi được. Hãy mở lại hồ sơ về trước bước đó nếu cần.");
            }
        }

        var from = record.Status;
        var to = RecordStateMachine.Realign(record.Status, next.ActiveSteps());
        _repo.AddHistory(await NewHistoryAsync(record, from, to, WorkflowAction.ChangeProfile, reason,
            $"Đổi diện quyết định: {current.Name} → {next.Name}.", ct));
        record.WorkflowProfileCode = next.Code;
        record.Status = to;
        record.UpdatedAt = DateTime.UtcNow;
        return null;
    }

    private sealed record SnapshotDrift(EvaluationRecord Record, MemberSnapshotSource Member, List<string> Changes)
    {
        /// <summary>Chức vụ đang giữ, để tính lại diện quyết định mặc định khi đổi cấp quyết định.</summary>
        public IReadOnlyCollection<HeldPosition>? Held { get; set; }
    }

    /// <summary>
    /// Kỳ dự thảo: ảnh chụp đi theo hồ sơ cán bộ hiện tại, trừ hồ sơ đã sửa tay. Kỳ đã mở: ảnh chụp cố định.
    /// </summary>
    private async Task<List<SnapshotDrift>> FindDraftSnapshotDriftAsync(EvaluationPeriod period, IReadOnlyCollection<EvaluationRecord> records, CancellationToken ct)
    {
        var drifts = new List<SnapshotDrift>();
        if (period.Status != PeriodStatus.Draft || records.Count == 0)
            return drifts;
        var edited = await _repo.GetRecordIdsWithActionAsync(period.Id, WorkflowAction.EditSnapshot, ct);
        var members = (await _repo.GetMembersAsync(records.Select(r => r.MemberId).Distinct().ToList(), ct)).ToDictionary(m => m.Id);
        static string Name(string? value) => string.IsNullOrWhiteSpace(value) ? "—" : value;
        static string Authority(ApprovalAuthority value) => value == ApprovalAuthority.CapTren ? "cấp trên" : "Đảng ủy cơ sở";

        foreach (var record in records)
        {
            if (edited.Contains(record.Id) || !members.TryGetValue(record.MemberId, out var member))
                continue;
            var changes = new List<string>();
            if (record.DepartmentId != member.DepartmentId)
                changes.Add($"Phòng {Name(record.Department?.Name)} → {Name(member.DepartmentName)}");
            if (record.PartyCellId != member.PartyCellId)
                changes.Add($"Chi bộ {Name(record.PartyCell?.Name)} → {Name(member.PartyCellName)}");
            if (record.ApprovalAuthority != member.ApprovalAuthority)
                changes.Add($"cấp quyết định {Authority(record.ApprovalAuthority)} → {Authority(member.ApprovalAuthority)}");
            if (changes.Count > 0)
                drifts.Add(new SnapshotDrift(record, member, changes));
        }
        if (drifts.Any(d => d.Record.ApprovalAuthority != d.Member.ApprovalAuthority))
        {
            var held = await _repo.GetHeldPositionsAsync(drifts.Select(d => d.Member.Id).Distinct().ToList(), DateTime.UtcNow, ct);
            foreach (var drift in drifts)
                drift.Held = held.GetValueOrDefault(drift.Member.Id);
        }
        return drifts;
    }

    /// <summary>
    /// Đổi cấp quyết định → hồ sơ đang dùng diện quyết định mặc định của cấp cũ chuyển sang mặc định của cấp mới.
    /// </summary>
    private static void ApplySnapshot(EvaluationRecord record, MemberSnapshotSource member, PeriodSettings settings, bool withNames,
        IReadOnlyCollection<HeldPosition>? held)
    {
        record.DepartmentId = member.DepartmentId;
        record.PartyCellId = member.PartyCellId;
        if (withNames)
        {
            record.Department = member.DepartmentId is { } departmentId
                ? new AdministrativeDepartment { Id = departmentId, Name = member.DepartmentName ?? string.Empty }
                : null;
            record.PartyCell = member.PartyCellId is { } cellId
                ? new PartyCell { Id = cellId, Name = member.PartyCellName ?? string.Empty }
                : null;
        }
        if (record.ApprovalAuthority == member.ApprovalAuthority)
            return;
        var usedDefault = string.Equals(record.WorkflowProfileCode, settings.ResolveProfile(null, record.ApprovalAuthority).Code, StringComparison.Ordinal)
            || string.Equals(record.WorkflowProfileCode, PositionRules.DefaultProfile(settings, record.ApprovalAuthority, held).Code, StringComparison.Ordinal);
        record.ApprovalAuthority = member.ApprovalAuthority;
        if (usedDefault)
            record.WorkflowProfileCode = PositionRules.DefaultProfile(settings, member.ApprovalAuthority, held).Code;
    }

    /// <summary>Bản chỉ đọc của kỳ dự thảo: hiện ảnh chụp sẽ được lưu khi mở kỳ.</summary>
    private async Task OverlayDraftSnapshotsAsync(EvaluationPeriod period, PeriodSettings settings, IReadOnlyCollection<EvaluationRecord> records, CancellationToken ct)
    {
        foreach (var drift in await FindDraftSnapshotDriftAsync(period, records, ct))
            ApplySnapshot(drift.Record, drift.Member, settings, withNames: true, drift.Held);
    }

    /// <summary>Ghi lịch sử từng hồ sơ; không lưu DbContext.</summary>
    private async Task<int> StageDraftSnapshotSyncAsync(EvaluationPeriod period, PeriodSettings settings, CancellationToken ct)
    {
        var drifts = await FindDraftSnapshotDriftAsync(period, await _repo.ListRecordsAsync(period.Id, ct), ct);
        if (drifts.Count == 0)
            return 0;
        var tracked = (await _repo.ListRecordsForUpdateAsync(period.Id, ct)).ToDictionary(r => r.Id);
        var now = DateTime.UtcNow;
        foreach (var drift in drifts)
        {
            if (!tracked.TryGetValue(drift.Record.Id, out var record))
                continue;
            ApplySnapshot(record, drift.Member, settings, withNames: false, drift.Held);
            record.UpdatedAt = now;
            _repo.AddHistory(await NewHistoryAsync(record, record.Status, record.Status, WorkflowAction.SyncSnapshot, null,
                "Cập nhật theo hồ sơ cán bộ khi mở kỳ: " + string.Join("; ", drift.Changes) + ".", ct));
        }
        return drifts.Count;
    }

    private async Task<PeriodParticipantDto> ReloadParticipantAsync(Guid periodId, Guid recordId, CancellationToken ct)
    {
        var period = await _repo.FindPeriodAsync(periodId, ct) ?? throw new NotFoundException("Không tìm thấy kỳ đánh giá.");
        var saved = (await _repo.ListRecordsAsync(periodId, ct)).First(r => r.Id == recordId);
        return WithNotRatedActions(ToParticipant(saved, ReadSettings(period), ReadCriteria(period), EvaluationMapping.Today(DateTime.UtcNow)),
            saved, period.Status);
    }

    #endregion

    #region Hỗ trợ

    private void EnsureManage() => _guard.Ensure(PermissionCodes.PeriodManage, AccessTarget.None);

    private static List<string> ValidateSettings(PeriodSettings settings) =>
        settings.Validate(WorkflowActions.IsAssignableStepPermission);

    // Lấy ngày nghỉ rộng hơn quý vì hạn rơi vào ngày nghỉ có thể dời sang trước hoặc sau.
    private async Task<List<DateOnly>> ListHolidaysAsync(int year, int quarter, CancellationToken ct)
    {
        var quarterStart = new DateOnly(year, (quarter - 1) * 3 + 1, 1);
        return (await _holidays.ListAsync(quarterStart.AddMonths(-1), quarterStart.AddMonths(3).AddDays(60), ct)).Select(h => h.Date).ToList();
    }

    /// <summary>Bản nháp/lưu trữ không chọn được cho kỳ.</summary>
    private async Task<CriteriaSet> LoadPublishedSetAsync(Guid id, CancellationToken ct)
    {
        var set = await _criteriaSets.FindAsync(id, ct)
            ?? throw new ValidationException("Không tìm thấy bộ tiêu chí đã chọn.");
        if (set.Status != CriteriaSetStatus.Published)
            throw new ValidationException($"Bộ tiêu chí \"{set.Name}\" đang ở trạng thái \"{CriteriaSetService.StatusName(set.Status)}\"; "
                + "kỳ chỉ chọn được bộ đã xuất bản.");
        return set;
    }

    private static void AttachCriteria(EvaluationPeriod period, CriteriaSet set, DateTime now)
    {
        period.CriteriaSetId = set.Id;
        period.CriteriaSnapshot = set.TakeSnapshot(now).ToJson();
    }

    private static CriteriaSnapshot? ReadCriteria(EvaluationPeriod period)
    {
        try
        {
            return period.GetCriteria();
        }
        catch (FormatException)
        {
            throw new ConflictException("Bộ tiêu chí đã lưu trong kỳ bị lỗi định dạng. Hãy chọn lại bộ tiêu chí cho kỳ (khi kỳ còn dự thảo).");
        }
    }

    private async Task<EvaluationPeriod> LoadForWriteAsync(Guid id, uint? version, CancellationToken ct)
    {
        if (version is null)
            throw new ValidationException("Thiếu phiên bản dữ liệu của kỳ. Hãy tải lại trang rồi thực hiện lại.");
        var period = await _repo.FindPeriodAsync(id, ct)
            ?? throw new NotFoundException("Không tìm thấy kỳ đánh giá.");
        if (period.Version != version)
            throw new ConflictException("Kỳ đánh giá đã được người khác cập nhật. Hãy tải lại trang để xem dữ liệu mới nhất.");
        return period;
    }

    private static PeriodSettings ReadSettings(EvaluationPeriod period)
    {
        try
        {
            return period.GetSettings();
        }
        catch (FormatException)
        {
            throw new ConflictException("Cấu hình của kỳ đánh giá bị lỗi định dạng. Hãy lưu lại cấu hình kỳ.");
        }
    }

    private string? _actorName;

    /// <summary>Họ tên người thao tác như các bước của luồng, không ghi tên đăng nhập.</summary>
    private async Task<string> ActorNameAsync(CancellationToken ct)
    {
        if (_actorName != null)
            return _actorName;
        var name = _currentUser.UserId is { } userId ? await _repo.GetMemberNameAsync(userId, ct) : null;
        if (string.IsNullOrWhiteSpace(name))
            name = _currentUser.UserName;
        return _actorName = string.IsNullOrWhiteSpace(name) ? "system" : name;
    }

    private async Task<EvaluationRecordHistory> NewHistoryAsync(EvaluationRecord record, RecordStatus? from, RecordStatus to, WorkflowAction action, string? reason, string comment, CancellationToken ct) => new()
    {
        RecordId = record.Id,
        FromStatus = from,
        ToStatus = to,
        Action = action,
        Reason = reason,
        ScoreBefore = record.EffectiveScore(),
        ScoreAfter = record.EffectiveScore(),
        GradeBefore = record.EffectiveGrade(),
        GradeAfter = record.EffectiveGrade(),
        ActorId = _currentUser.UserId,
        ActorName = await ActorNameAsync(ct),
        Comment = comment,
        CreatedAt = DateTime.UtcNow
    };

    /// <summary>Sau khi đổi khung: tính lại điểm nhiệm vụ đã nhập tỷ lệ và tổng điểm tự chấm; trả số nhiệm vụ đã tính lại.</summary>
    private static int RescoreTasksForFrame(EvaluationRecord record, CriteriaSnapshot? criteria)
    {
        if (criteria == null || RecordWeightFrames.Effective(record, criteria.Content) is not { } frame)
            return 0;
        var rounding = criteria.Content.Parameters.Rounding;
        var tasks = record.Tasks.Where(t => !t.IsDeleted).ToList();
        var count = TaskSelfScores.Rescore(tasks, frame, rounding.TaskScore);
        if (count == 0)
            return 0;
        record.TasksScore = EvaluationScoring.TasksScore(tasks.Select(t => t.SelfScore), rounding.TasksTotal);
        record.TotalSelfScore = EvaluationScoring.TotalScore(record.GeneralCriteriaScore, record.TasksScore, rounding.Total);
        return count;
    }

    /// <summary>Hồ sơ đã công bố không còn bước chờ nên không tính hạn; hồ sơ Chưa xếp loại không đi các bước nên cũng không tính.</summary>
    private static PeriodParticipantDto ToParticipant(EvaluationRecord r, PeriodSettings settings, CriteriaSnapshot? criteria, DateOnly today)
    {
        var profile = EvaluationMapping.ProfileOf(settings, r);
        var step = WorkflowSteps.StepOf(r.Status);
        var deadline = step.HasValue && !r.IsMarkedNotRated() ? profile.Deadline(step.Value) : null;
        var (daysOverdue, daysLeft) = EvaluationMapping.DeadlineDistance(deadline, today);
        return new PeriodParticipantDto
        {
            RecordId = r.Id,
            Version = r.Version,
            MemberId = r.MemberId,
            Username = r.Member?.Username ?? string.Empty,
            FullName = r.Member?.FullName ?? string.Empty,
            DepartmentId = r.DepartmentId,
            DepartmentName = r.Department?.Name,
            PartyCellId = r.PartyCellId,
            PartyCellName = r.PartyCell?.Name,
            WeightFrameCode = r.WeightFrameCode,
            WeightFrameName = criteria?.Content.FindFrame(r.WeightFrameCode)?.Name,
            WeightFrameLocked = !RecordWeightFrames.CanChangeFrame(r),
            ApprovalAuthority = r.ApprovalAuthority.ToString(),
            WorkflowProfileCode = profile.Code,
            WorkflowProfileName = profile.Name,
            Status = r.Status.ToString(),
            StatusDisplayName = profile.StatusDisplayName(r.Status),
            CurrentStep = step.HasValue ? WorkflowSteps.Code(step.Value) : null,
            CurrentStepName = step.HasValue ? profile.StepDisplayName(step.Value) : null,
            CurrentStepDeadline = deadline,
            DaysOverdue = daysOverdue,
            DaysLeft = daysLeft,
            NotRatedReason = r.NotRatedReason
        };
    }

    #endregion
}
