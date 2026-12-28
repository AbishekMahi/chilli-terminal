using System;
#if !MAC
using System.Runtime.InteropServices;
#endif

// Does the system say that this connection costs money or is to be used sparingly? Then nothing is downloaded ahead of time.
// Windows: INetworkCostManager::GetCost. Mac: NWPath (app-mac/MacNetworkCost.cs). When the system cannot tell, the answer is no.
static partial class NetworkCost
{
    // NLM_CONNECTION_COST: fixed, variable, over the data limit, roaming, near the data limit
    const uint Sparingly = 0x2 | 0x4 | 0x10000 | 0x40000 | 0x80000;

    public static bool Costs(uint windowsCost)
    {
        return (windowsCost & Sparingly) != 0;
    }

#if !MAC
    [ComImport, Guid("DCB00008-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface INetworkCostManager
    {
        void GetCost(out uint cost, IntPtr destination);
    }

    [ComImport, Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B")]
    class NetworkListManager { }

    public static bool Metered()
    {
        try
        {
            var manager = new NetworkListManager();
            try
            {
                ((INetworkCostManager)manager).GetCost(out uint cost, IntPtr.Zero);
                return Costs(cost);
            }
            finally
            {
                Marshal.ReleaseComObject(manager);
            }
        }
        catch (Exception)
        {
            return false; // no network list service
        }
    }
#endif
}
