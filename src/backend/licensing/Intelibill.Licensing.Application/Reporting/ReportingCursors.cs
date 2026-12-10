namespace Intelibill.Licensing.Application.Reporting;

/// <summary>
/// The cursor protector as a dispatched handler takes it. The protector is a singleton, which Wolverine would resolve
/// once into the generated handler class; registered scoped, this wrapper is located from the message's scope.
/// </summary>
public sealed record ReportingCursors(IReportingCursorProtector Protector);
