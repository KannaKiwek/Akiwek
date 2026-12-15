using System.Diagnostics;

namespace Skua.Core.Messaging;

public class AddProcessMessage
{
    public AddProcessMessage(Process process, string accountName, bool suppressWatchdog = false)
    {
        Process = process;
        AccountName = accountName;
        SuppressWatchdog = suppressWatchdog;
    }

    public Process Process { get; }
    public string AccountName { get; }
    public bool SuppressWatchdog { get; }
}