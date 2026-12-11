namespace Intelibill.Application.Common.Interfaces;

public interface IGstCatalogueScanSignal
{
    void Signal();
    ValueTask WaitAsync(CancellationToken cancellationToken);
}
