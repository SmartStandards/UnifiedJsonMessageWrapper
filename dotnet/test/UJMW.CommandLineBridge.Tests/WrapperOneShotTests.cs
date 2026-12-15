using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;

namespace UJMW.CommandLineBridge.Tests {

  /// <summary>
  /// Characterization tests of the server side ('CommandLineWrapper') in ONE-SHOT mode (arguments).
  /// These tests pin the as-is wire behavior (see skill 'ujmw-commandline-bridge-development', section 2.1).
  /// Tests marked with a debt id pin questionable behavior which must NOT be changed silently (non-breaking guarantee).
  /// </summary>
  [TestClass]
  public class WrapperOneShotTests {

    [TestCleanup]
    public void Cleanup() {

      TestHostRunner.KillLeftOverHosts();

    }

    [TestMethod]
    [Timeout(30000)]
    public void OneShot_MethodWithReturnValue_WritesWrapperJson() {

      ProcessResult result = TestHostRunner.RunOneShot("Add", "{\"a\":2,\"b\":3}");

      Assert.AreEqual(0, result.ExitCode);
      CollectionAssert.AreEqual(new string[] { "{\"return\":5,\"fault\":null}" }, result.GetStdOutLines());

    }

    [TestMethod]
    [Timeout(30000)]
    public void OneShot_ParameterNamesAreCaseInsensitive() {

      ProcessResult result = TestHostRunner.RunOneShot("Add", "{\"A\":2,\"B\":3}");

      CollectionAssert.AreEqual(new string[] { "{\"return\":5,\"fault\":null}" }, result.GetStdOutLines());

    }

    [TestMethod]
    [Timeout(30000)]
    public void OneShot_OutParameter_IsAdditionalProperty() {

      ProcessResult result = TestHostRunner.RunOneShot("GetOut", "{\"value\":7}");

      CollectionAssert.AreEqual(new string[] { "{\"return\":null,\"fault\":null,\"result\":\"Value:7\"}" }, result.GetStdOutLines());

    }

    [TestMethod]
    [Timeout(30000)]
    public void OneShot_WithoutParamsJson_UsesEmptyObject() {

      ProcessResult result = TestHostRunner.RunOneShot("Optional");

      CollectionAssert.AreEqual(new string[] { "{\"return\":\"default\",\"fault\":null}" }, result.GetStdOutLines());

    }

    [TestMethod]
    [Timeout(30000)]
    public void OneShot_NonAsciiContent_IsTransportedAsUtf8() {

      ProcessResult result = TestHostRunner.RunOneShot("Echo", "{\"text\":\"ÄÖÜäöüß\"}");

      CollectionAssert.AreEqual(new string[] { "{\"return\":\"ÄÖÜäöüß\",\"fault\":null}" }, result.GetStdOutLines());

    }

    /// <summary>
    /// Pins D-05: the fault text is the concatenation of the (generic) TargetInvocationException message and the inner message.
    /// </summary>
    [TestMethod]
    [Timeout(30000)]
    public void OneShot_ServiceException_IsReturnedAsFault_D05() {

      ProcessResult result = TestHostRunner.RunOneShot("Fail", "{\"message\":\"boom\"}");

      Assert.AreEqual(0, result.ExitCode);
      string[] lines = result.GetStdOutLines();
      Assert.AreEqual(1, lines.Length);
      StringAssert.StartsWith(lines[0], "{\"return\":null,\"fault\":\"");
      StringAssert.EndsWith(lines[0], "boom\"}");

    }

    /// <summary>
    /// Pins D-06: dispatch errors are plain text lines and the exit code is 0.
    /// </summary>
    [TestMethod]
    [Timeout(30000)]
    public void OneShot_UnknownMethod_WritesPlainTextError_D06() {

      ProcessResult result = TestHostRunner.RunOneShot("Nope", "{}");

      Assert.AreEqual(0, result.ExitCode);
      CollectionAssert.AreEqual(new string[] { "Error: Method 'Nope' not found." }, result.GetStdOutLines());

    }

    /// <summary>
    /// Pins D-06: missing mandatory parameters lead to a plain text error.
    /// </summary>
    [TestMethod]
    [Timeout(30000)]
    public void OneShot_MissingMandatoryParameter_WritesPlainTextError_D06() {

      ProcessResult result = TestHostRunner.RunOneShot("Add", "{\"a\":1}");

      CollectionAssert.AreEqual(
        new string[] { "Error: No suitable overload for method 'Add' with provided parameters." },
        result.GetStdOutLines()
      );

    }

    /// <summary>
    /// Pins D-01: invalid parameter JSON is silently treated as '{}' (a method with optional parameters is executed with defaults).
    /// </summary>
    [TestMethod]
    [Timeout(30000)]
    public void OneShot_InvalidJson_IsTreatedAsEmptyObject_D01() {

      ProcessResult result = TestHostRunner.RunOneShot("Optional", "{this is no json");

      CollectionAssert.AreEqual(new string[] { "{\"return\":\"default\",\"fault\":null}" }, result.GetStdOutLines());

    }

    /// <summary>
    /// Pins D-07: output written by the service code is interleaved with the protocol output.
    /// </summary>
    [TestMethod]
    [Timeout(30000)]
    public void OneShot_ServiceOutput_IsInterleavedWithResult_D07() {

      ProcessResult result = TestHostRunner.RunOneShot("WriteNoiseToStdOut", "{}");

      CollectionAssert.AreEqual(
        new string[] { "some noise from the service", "{\"return\":\"ok\",\"fault\":null}" },
        result.GetStdOutLines()
      );

    }

  }

}
