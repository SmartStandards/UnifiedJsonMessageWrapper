using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using UJMW.CommandLineTestHost;

namespace UJMW.CommandLineBridge.Tests {

  /// <summary>
  /// Characterization and regression tests of the client side ('CommandLineExecutor').
  /// The executor is driven directly via 'IAbstractCallInvoker.InvokeCall' (as the dynamic proxy does).
  /// See skill 'ujmw-commandline-bridge-development', sections 2 and 5.2.
  /// </summary>
  [TestClass]
  public class ExecutorTests {

    [TestCleanup]
    public void Cleanup() {

      TestHostRunner.KillLeftOverHosts();

    }

    #region " Helpers "

    /// <summary>
    /// Invokes a method of the test contract via the given executor (like the dynamic proxy does).
    /// </summary>
    private static object Invoke(CommandLineExecutor executor, string methodName, object[] arguments) {

      MethodInfo method = typeof(ITestCliService).GetMethod(methodName);
      string[] argumentNames = method.GetParameters().Select((p) => p.Name).ToArray();

      return executor.InvokeCall(methodName, method, arguments, argumentNames, null);

    }

    private static CommandLineExecutor CreateExecutor(CommandLineCallMode callMode) {

      return new CommandLineExecutor(typeof(ITestCliService), TestHostRunner.ExePath, callMode);

    }

    #endregion

    #region " PerCall "

    [TestMethod]
    [Timeout(30000)]
    public void PerCall_ReturnValue_IsDeserialized() {

      using (CommandLineExecutor executor = CreateExecutor(CommandLineCallMode.PerCall)) {

        object result = Invoke(executor, "Add", new object[] { 2, 3 });

        Assert.AreEqual(5, result);

      }

    }

    [TestMethod]
    [Timeout(30000)]
    public void PerCall_OutParameter_IsWrittenBackIntoArguments() {

      using (CommandLineExecutor executor = CreateExecutor(CommandLineCallMode.PerCall)) {

        object[] arguments = new object[] { 7, null };
        Invoke(executor, "GetOut", arguments);

        Assert.AreEqual("Value:7", arguments[1]);

      }

    }

    [TestMethod]
    [Timeout(30000)]
    public void PerCall_StringWithQuotesAndNonAscii_RoundTrip() {

      using (CommandLineExecutor executor = CreateExecutor(CommandLineCallMode.PerCall)) {

        object result = Invoke(executor, "Echo", new object[] { "say \"hello\" ÄÖÜß" });

        Assert.AreEqual("say \"hello\" ÄÖÜß", result);

      }

    }

    /// <summary>
    /// Regression test for D-24: backslashes in front of quotes must survive the argument quoting.
    /// </summary>
    [TestMethod]
    [Timeout(30000)]
    public void PerCall_StringWithBackslashes_RoundTrip_D24() {

      using (CommandLineExecutor executor = CreateExecutor(CommandLineCallMode.PerCall)) {

        object result = Invoke(executor, "Echo", new object[] { "C:\\temp\\ and \\\"quoted\\\" end\\" });

        Assert.AreEqual("C:\\temp\\ and \\\"quoted\\\" end\\", result);

      }

    }

    [TestMethod]
    [Timeout(30000)]
    public void PerCall_NoiseLinesBeforeResult_AreSkipped() {

      using (CommandLineExecutor executor = CreateExecutor(CommandLineCallMode.PerCall)) {

        object result = Invoke(executor, "WriteNoiseToStdOut", new object[0]);

        Assert.AreEqual("ok", result);

      }

    }

    /// <summary>
    /// Pins D-26: a remote fault is NOT thrown, instead the raw response JSON line is returned as result.
    /// </summary>
    [TestMethod]
    [Timeout(30000)]
    public void PerCall_RemoteFault_ReturnsRawJsonLine_D26() {

      using (CommandLineExecutor executor = CreateExecutor(CommandLineCallMode.PerCall)) {

        object result = Invoke(executor, "Fail", new object[] { "boom" });

        Assert.IsInstanceOfType(result, typeof(string));
        StringAssert.StartsWith((string)result, "{\"return\":null,\"fault\":\"");

      }

    }

    /// <summary>
    /// Pins D-06/D-25: plain text errors of the server lead to a generic exception.
    /// </summary>
    [TestMethod]
    [Timeout(30000)]
    public void PerCall_UnknownMethod_ThrowsGenericException_D25() {

      using (CommandLineExecutor executor = CreateExecutor(CommandLineCallMode.PerCall)) {

        MethodInfo method = typeof(ITestCliService).GetMethod("Add");

        Exception ex = Assert.ThrowsExactly<Exception>(() => {
          executor.InvokeCall("Nope", method, new object[] { 1, 2 }, new string[] { "a", "b" }, null);
        });

        StringAssert.StartsWith(ex.Message, "Failed to invoke command line method: No valid JSON response with 'return' property found: Error: Method 'Nope' not found.");

      }

    }

    /// <summary>
    /// Regression test for D-23: a child writing a lot to stderr must not deadlock the call.
    /// </summary>
    [TestMethod]
    [Timeout(30000)]
    public void PerCall_MuchStdErrOutput_DoesNotDeadlock_D23() {

      using (CommandLineExecutor executor = CreateExecutor(CommandLineCallMode.PerCall)) {

        object result = Invoke(executor, "WriteToStdErr", new object[] { 500 });

        Assert.AreEqual("done", result);

      }

    }

    #endregion

    #region " Persistent "

    [TestMethod]
    [Timeout(30000)]
    public void Persistent_ReturnValue_IsDeserialized() {

      using (CommandLineExecutor executor = CreateExecutor(CommandLineCallMode.Persistent)) {

        Assert.AreEqual(5, Invoke(executor, "Add", new object[] { 2, 3 }));
        Assert.AreEqual(7, Invoke(executor, "Add", new object[] { 3, 4 }));

      }

    }

    [TestMethod]
    [Timeout(30000)]
    public void Persistent_OutParameter_IsWrittenBackIntoArguments() {

      using (CommandLineExecutor executor = CreateExecutor(CommandLineCallMode.Persistent)) {

        object[] arguments = new object[] { 7, null };
        Invoke(executor, "GetOut", arguments);

        Assert.AreEqual("Value:7", arguments[1]);

      }

    }

    [TestMethod]
    [Timeout(30000)]
    public void Persistent_NonAsciiAndHash_RoundTrip() {

      using (CommandLineExecutor executor = CreateExecutor(CommandLineCallMode.Persistent)) {

        object result = Invoke(executor, "Echo", new object[] { "C# ÄÖÜß #TASK99" });

        Assert.AreEqual("C# ÄÖÜß #TASK99", result);

      }

    }

    [TestMethod]
    [Timeout(30000)]
    public void Persistent_ParallelCalls_AreCorrelatedByTaskId() {

      using (CommandLineExecutor executor = CreateExecutor(CommandLineCallMode.Persistent)) {

        Task<object> slow = Task.Run(() => Invoke(executor, "Delay", new object[] { 1500 }));
        Task<object>[] fast = Enumerable.Range(0, 10).Select(
          (i) => Task.Run(() => Invoke(executor, "Add", new object[] { i, 100 }))
        ).ToArray();

        for (int i = 0; i < fast.Length; i++) {
          Assert.AreEqual(i + 100, fast[i].Result);
        }

        Assert.AreEqual("slept", slow.Result);

      }

    }

    [TestMethod]
    [Timeout(30000)]
    public void Persistent_UncorrelatedNoiseLines_AreIgnored() {

      using (CommandLineExecutor executor = CreateExecutor(CommandLineCallMode.Persistent)) {

        Assert.AreEqual("ok", Invoke(executor, "WriteNoiseToStdOut", new object[0]));

      }

    }

    /// <summary>
    /// Pins D-26: a remote fault is NOT thrown, instead the raw response JSON line is returned as result.
    /// </summary>
    [TestMethod]
    [Timeout(30000)]
    public void Persistent_RemoteFault_ReturnsRawJsonLine_D26() {

      using (CommandLineExecutor executor = CreateExecutor(CommandLineCallMode.Persistent)) {

        object result = Invoke(executor, "Fail", new object[] { "boom" });

        Assert.IsInstanceOfType(result, typeof(string));
        StringAssert.StartsWith((string)result, "{\"return\":null,\"fault\":\"");

      }

    }

    /// <summary>
    /// Pins D-25: plain text errors of the server lead to a generic exception.
    /// </summary>
    [TestMethod]
    [Timeout(30000)]
    public void Persistent_UnknownMethod_ThrowsGenericException_D25() {

      using (CommandLineExecutor executor = CreateExecutor(CommandLineCallMode.Persistent)) {

        MethodInfo method = typeof(ITestCliService).GetMethod("Add");

        Exception ex = Assert.ThrowsExactly<Exception>(() => {
          executor.InvokeCall("Nope", method, new object[] { 1, 2 }, new string[] { "a", "b" }, null);
        });

        Assert.AreEqual("No valid JSON response with 'return' property found: Error: Method 'Nope' not found.", ex.Message);

      }

    }

    /// <summary>
    /// Regression test for D-20: a child writing a lot to stderr must not block the persistent process.
    /// </summary>
    [TestMethod]
    [Timeout(30000)]
    public void Persistent_MuchStdErrOutput_DoesNotDeadlock_D20() {

      using (CommandLineExecutor executor = CreateExecutor(CommandLineCallMode.Persistent)) {

        Assert.AreEqual("done", Invoke(executor, "WriteToStdErr", new object[] { 500 }));
        Assert.AreEqual(3, Invoke(executor, "Add", new object[] { 1, 2 }));

      }

    }

    /// <summary>
    /// Pins D-27: an unexpected exit fails the pending call, the process is restarted automatically.
    /// </summary>
    [TestMethod]
    [Timeout(30000)]
    public void Persistent_ProcessCrash_FailsPendingCall_AndRestarts_D27() {

      using (CommandLineExecutor executor = CreateExecutor(CommandLineCallMode.Persistent)) {

        Assert.ThrowsExactly<Exception>(() => {
          Invoke(executor, "ExitProcess", new object[] { 3 });
        });

        Task.Delay(2000).Wait();

        Assert.AreEqual(3, Invoke(executor, "Add", new object[] { 1, 2 }));

      }

    }

    /// <summary>
    /// Regression test for D-22: disposing the executor must not leave a pending call hanging forever.
    /// </summary>
    [TestMethod]
    [Timeout(30000)]
    public void Persistent_DisposeWithPendingCall_DoesNotHang_D22() {

      CommandLineExecutor executor = CreateExecutor(CommandLineCallMode.Persistent);

      Task<object> pending = Task.Run(() => Invoke(executor, "Delay", new object[] { 20000 }));
      Task.Delay(1000).Wait();

      executor.Dispose();

      bool completed = ((Task)pending).ContinueWith((t) => { }).Wait(10000);
      Assert.IsTrue(completed, "The pending call did not complete after Dispose.");
      Assert.IsTrue(pending.IsFaulted, "The pending call must fail after Dispose.");

    }

    #endregion

  }

}
