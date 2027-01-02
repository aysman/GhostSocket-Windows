using System;

namespace GhostSocket.App.Services;

public static class RdpSessionHostFactory
{
    public static IRdpSessionHost Create(RdpBackendKind preferred = RdpBackendKind.FreeRdp3)
    {
        return preferred switch
        {
            RdpBackendKind.FreeRdp3 => new FreeRdpSessionHost(),
            _ => throw new NotSupportedException($"Nieobsługiwany backend RDP: {preferred}")
        };
    }
}
