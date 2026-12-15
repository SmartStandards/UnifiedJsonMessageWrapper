using UJMW.CommandLineFacade;

namespace UJMW.CommandLineTestHost {

  internal class Program {

    /// <summary>
    /// Entry point: exposes the test contract via the UJMW command-line bridge.
    /// </summary>
    private static void Main(string[] args) {

      CommandLineWrapper.RegisterService<ITestCliService>(() => new TestCliService());

      CommandLineWrapper.InvokeFromCommandLine(args);

    }

  }

}
