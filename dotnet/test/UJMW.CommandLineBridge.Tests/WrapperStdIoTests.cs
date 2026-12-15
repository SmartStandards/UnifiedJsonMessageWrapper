using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Linq;

namespace UJMW.CommandLineBridge.Tests {

  /// <summary>
  /// Characterization tests of the server side ('CommandLineWrapper') in STDIO mode (no arguments).
  /// These tests pin the as-is line protocol (see skill 'ujmw-commandline-bridge-development', section 2.2).
  /// </summary>
  [TestClass]
  public class WrapperStdIoTests {

    [TestCleanup]
    public void Cleanup() {

      TestHostRunner.KillLeftOverHosts();

    }

    [TestMethod]
    [Timeout(30000)]
    public void StdIo_RequestWithTaskId_IsAnsweredWithTaskIdPrefix() {

      ProcessResult result = TestHostRunner.RunStdIoSession(new string[] { "Add {\"a\":1,\"b\":2} #T1" }, true);

      Assert.AreEqual(0, result.ExitCode);
      CollectionAssert.AreEqual(new string[] { "#T1 {\"return\":3,\"fault\":null}" }, result.GetStdOutLines());

    }

    [TestMethod]
    [Timeout(30000)]
    public void StdIo_RequestWithoutTaskId_IsAnsweredWithoutPrefix() {

      ProcessResult result = TestHostRunner.RunStdIoSession(new string[] { "Add {\"a\":1,\"b\":2}" }, true);

      CollectionAssert.AreEqual(new string[] { "{\"return\":3,\"fault\":null}" }, result.GetStdOutLines());

    }

    [TestMethod]
    [Timeout(30000)]
    public void StdIo_MethodNameOnly_UsesEmptyObject() {

      ProcessResult result = TestHostRunner.RunStdIoSession(new string[] { "Optional" }, true);

      CollectionAssert.AreEqual(new string[] { "{\"return\":\"default\",\"fault\":null}" }, result.GetStdOutLines());

    }

    [TestMethod]
    [Timeout(30000)]
    public void StdIo_MethodNameAndTaskIdOnly_UsesEmptyObject() {

      ProcessResult result = TestHostRunner.RunStdIoSession(new string[] { "Optional #T9" }, true);

      CollectionAssert.AreEqual(new string[] { "#T9 {\"return\":\"default\",\"fault\":null}" }, result.GetStdOutLines());

    }

    [TestMethod]
    [Timeout(30000)]
    public void StdIo_HashInsideJson_WithTaskId_IsParsedCorrectly() {

      ProcessResult result = TestHostRunner.RunStdIoSession(new string[] { "Echo {\"text\":\"C# rocks\"} #T1" }, true);

      CollectionAssert.AreEqual(new string[] { "#T1 {\"return\":\"C# rocks\",\"fault\":null}" }, result.GetStdOutLines());

    }

    /// <summary>
    /// Regression test for D-02: a '#' inside the JSON of a request WITHOUT task id must not be taken as task id.
    /// (As-is behavior before the fix: the JSON was truncated and the answer got a bogus prefix.)
    /// </summary>
    [TestMethod]
    [Timeout(30000)]
    public void StdIo_HashInsideJson_WithoutTaskId_IsNotTakenAsTaskId_D02() {

      ProcessResult result = TestHostRunner.RunStdIoSession(new string[] { "Echo {\"text\":\"C# rocks\"}" }, true);

      CollectionAssert.AreEqual(new string[] { "{\"return\":\"C# rocks\",\"fault\":null}" }, result.GetStdOutLines());

    }

    /// <summary>
    /// Regression test for D-02: a '#' token without whitespace inside a JSON string must not be taken as task id.
    /// </summary>
    [TestMethod]
    [Timeout(30000)]
    public void StdIo_HashTokenInsideJsonString_WithoutTaskId_IsNotTakenAsTaskId_D02() {

      ProcessResult result = TestHostRunner.RunStdIoSession(new string[] { "Echo {\"text\":\"see #42\"}" }, true);

      CollectionAssert.AreEqual(new string[] { "{\"return\":\"see #42\",\"fault\":null}" }, result.GetStdOutLines());

    }

    [TestMethod]
    [Timeout(30000)]
    public void StdIo_TaskIdWithoutSeparatingWhitespace_IsStillRecognized() {

      ProcessResult result = TestHostRunner.RunStdIoSession(new string[] { "Add {\"a\":1,\"b\":2}#T1" }, true);

      CollectionAssert.AreEqual(new string[] { "#T1 {\"return\":3,\"fault\":null}" }, result.GetStdOutLines());

    }

    [TestMethod]
    [Timeout(30000)]
    public void StdIo_UnknownMethod_IsAnsweredWithCorrelatedPlainTextError_D06() {

      ProcessResult result = TestHostRunner.RunStdIoSession(new string[] { "Nope {} #T1" }, true);

      CollectionAssert.AreEqual(new string[] { "#T1 Error: Method 'Nope' not found." }, result.GetStdOutLines());

    }

    /// <summary>
    /// The planned handshake (see epic) relies on this legacy behavior: 'UJMW?' is answered as unknown method.
    /// </summary>
    [TestMethod]
    [Timeout(30000)]
    public void StdIo_LegacyServer_AnswersHandshakeAsUnknownMethod() {

      ProcessResult result = TestHostRunner.RunStdIoSession(new string[] { "UJMW? #INFO" }, true);

      CollectionAssert.AreEqual(new string[] { "#INFO Error: Method 'UJMW?' not found." }, result.GetStdOutLines());

    }

    [TestMethod]
    [Timeout(30000)]
    public void StdIo_EmptyLines_AreSkipped() {

      ProcessResult result = TestHostRunner.RunStdIoSession(new string[] { "", "   ", "Add {\"a\":1,\"b\":1} #T1" }, true);

      CollectionAssert.AreEqual(new string[] { "#T1 {\"return\":2,\"fault\":null}" }, result.GetStdOutLines());

    }

    [TestMethod]
    [Timeout(30000)]
    public void StdIo_StopIsCaseInsensitive_AndIgnoresFollowingLines() {

      ProcessResult result = TestHostRunner.RunStdIoSession(
        new string[] { "Add {\"a\":1,\"b\":1} #T1", "  stop  ", "Add {\"a\":2,\"b\":2} #T2" }, false
      );

      Assert.AreEqual(0, result.ExitCode);
      CollectionAssert.AreEqual(new string[] { "#T1 {\"return\":2,\"fault\":null}" }, result.GetStdOutLines());

    }

    [TestMethod]
    [Timeout(30000)]
    public void StdIo_EndOfInput_TerminatesAfterPendingRequests() {

      ProcessResult result = TestHostRunner.RunStdIoSession(new string[] { "Delay {\"milliseconds\":500} #T1" }, false);

      Assert.AreEqual(0, result.ExitCode);
      CollectionAssert.AreEqual(new string[] { "#T1 {\"return\":\"slept\",\"fault\":null}" }, result.GetStdOutLines());

    }

    [TestMethod]
    [Timeout(30000)]
    public void StdIo_Requests_AreAnsweredInCompletionOrder() {

      ProcessResult result = TestHostRunner.RunStdIoSession(
        new string[] { "Delay {\"milliseconds\":1500} #SLOW", "Add {\"a\":1,\"b\":1} #FAST" }, true
      );

      CollectionAssert.AreEqual(
        new string[] { "#FAST {\"return\":2,\"fault\":null}", "#SLOW {\"return\":\"slept\",\"fault\":null}" },
        result.GetStdOutLines()
      );

    }

    [TestMethod]
    [Timeout(30000)]
    public void StdIo_OutParameterAndFault_HaveTheSameShapeAsOneShot() {

      ProcessResult result = TestHostRunner.RunStdIoSession(
        new string[] { "GetOut {\"value\":7} #T1" }, true
      );

      CollectionAssert.AreEqual(new string[] { "#T1 {\"return\":null,\"fault\":null,\"result\":\"Value:7\"}" }, result.GetStdOutLines());

    }

    [TestMethod]
    [Timeout(30000)]
    public void StdIo_ServiceOutput_IsInterleaved_D07() {

      ProcessResult result = TestHostRunner.RunStdIoSession(new string[] { "WriteNoiseToStdOut {} #T1" }, true);

      CollectionAssert.AreEqual(
        new string[] { "some noise from the service", "#T1 {\"return\":\"ok\",\"fault\":null}" },
        result.GetStdOutLines()
      );

    }

    /// <summary>
    /// Target behavior for D-08 (input encoding of redirected stdin). As-is the server decodes stdin with the
    /// console input code page, which matches the encoding used by existing clients (incl. 'CommandLineExecutor').
    /// Switching to UTF-8 unconditionally would break those clients, so this is deferred to the negotiated handshake (P1).
    /// </summary>
    [TestMethod]
    [Timeout(30000)]
    [Ignore("D-08: deferred to the negotiated handshake (P1), an unconditional change would be breaking.")]
    public void StdIo_NonAsciiContent_RoundTrip_D08() {

      ProcessResult result = TestHostRunner.RunStdIoSession(new string[] { "Echo {\"text\":\"ÄÖÜäöüß\"} #T1" }, true);

      CollectionAssert.AreEqual(new string[] { "#T1 {\"return\":\"ÄÖÜäöüß\",\"fault\":null}" }, result.GetStdOutLines());

    }

  }

}
