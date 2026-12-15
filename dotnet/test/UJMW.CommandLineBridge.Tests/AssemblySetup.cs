using Microsoft.VisualStudio.TestTools.UnitTesting;

[assembly: DoNotParallelize]

namespace UJMW.CommandLineBridge.Tests {

  /// <summary>
  /// Assembly-wide cleanup of left over test host processes (a hanging test must not block the next ones).
  /// </summary>
  [TestClass]
  public class AssemblySetup {

    /// <summary>
    /// Kills all test host processes after the test run.
    /// </summary>
    [AssemblyCleanup]
    public static void KillLeftOverHosts() {

      TestHostRunner.KillLeftOverHosts();

    }

  }

}
