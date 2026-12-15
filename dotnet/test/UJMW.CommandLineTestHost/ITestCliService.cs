using System;
using System.Threading;

namespace UJMW.CommandLineTestHost {

  /// <summary>
  /// Contract used by the command-line bridge tests (characterization and regression tests).
  /// Every method exists to provoke a specific behavior of the bridge.
  /// </summary>
  public interface ITestCliService {

    int Add(int a, int b);

    string Echo(string text);

    string Optional(string text = "default");

    void GetOut(int value, out string result);

    void Fail(string message);

    int FailWithResult(string message);

    string WriteToStdErr(int lineCount);

    string WriteNoiseToStdOut();

    string Delay(int milliseconds);

    void ExitProcess(int exitCode);

  }

  /// <summary>
  /// Implementation of the test contract.
  /// </summary>
  public class TestCliService : ITestCliService {

    /// <summary>
    /// Returns the sum of both values.
    /// </summary>
    public int Add(int a, int b) {

      return a + b;

    }

    /// <summary>
    /// Returns the given text unchanged.
    /// </summary>
    public string Echo(string text) {

      return text;

    }

    /// <summary>
    /// Returns the given text, or 'default' if the parameter was omitted.
    /// </summary>
    public string Optional(string text = "default") {

      return text;

    }

    /// <summary>
    /// Returns a formatted value via out parameter.
    /// </summary>
    public void GetOut(int value, out string result) {

      result = "Value:" + value.ToString();

    }

    /// <summary>
    /// Always throws an exception with the given message.
    /// </summary>
    public void Fail(string message) {

      throw new InvalidOperationException(message);

    }

    /// <summary>
    /// Always throws an exception with the given message (method with return value).
    /// </summary>
    public int FailWithResult(string message) {

      throw new InvalidOperationException(message);

    }

    /// <summary>
    /// Writes a lot of content to stderr (to provoke full pipe buffers on the client side).
    /// </summary>
    public string WriteToStdErr(int lineCount) {

      string payload = new string('E', 1000);

      for (int i = 0; i < lineCount; i++) {
        Console.Error.WriteLine(payload);
      }

      Console.Error.Flush();

      return "done";

    }

    /// <summary>
    /// Writes an unrelated line to stdout before returning (protocol pollution).
    /// </summary>
    public string WriteNoiseToStdOut() {

      Console.WriteLine("some noise from the service");

      return "ok";

    }

    /// <summary>
    /// Waits for the given time and returns 'slept'.
    /// </summary>
    public string Delay(int milliseconds) {

      Thread.Sleep(milliseconds);

      return "slept";

    }

    /// <summary>
    /// Terminates the process immediately.
    /// </summary>
    public void ExitProcess(int exitCode) {

      Environment.Exit(exitCode);

    }

  }

}
