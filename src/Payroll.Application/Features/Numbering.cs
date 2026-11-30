using MediatR;

namespace Payroll.Application.Features;

public sealed record SequenceDto(string Type, string Label, string Prefix, string Suffix, int Padding, long NextNumber, bool Automatic, bool ResetsYearly,
    string Preview, bool CanBeManual);
public sealed record SaveSequenceRequest(string? Prefix, string? Suffix, int Padding, long NextNumber, bool Automatic, bool ResetsYearly);

public interface INumberingService
{
    Task<IReadOnlyList<SequenceDto>> ListAsync(CancellationToken ct);
    Task<SequenceDto> SaveAsync(string type, SaveSequenceRequest request, CancellationToken ct);
}

public record SequencesQuery : IRequest<IReadOnlyList<SequenceDto>>;
public record SaveSequenceCommand(string Type, SaveSequenceRequest Body) : IRequest<SequenceDto>;

public sealed class NumberingHandlers : IRequestHandler<SequencesQuery, IReadOnlyList<SequenceDto>>, IRequestHandler<SaveSequenceCommand, SequenceDto>
{
    private readonly INumberingService _s;
    public NumberingHandlers(INumberingService s) => _s = s;
    public Task<IReadOnlyList<SequenceDto>> Handle(SequencesQuery r, CancellationToken ct) => _s.ListAsync(ct);
    public Task<SequenceDto> Handle(SaveSequenceCommand r, CancellationToken ct) => _s.SaveAsync(r.Type, r.Body, ct);
}
