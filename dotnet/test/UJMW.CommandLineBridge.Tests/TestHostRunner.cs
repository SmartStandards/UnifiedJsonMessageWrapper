using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace UJMW.CommandLineBridge.Tests {

  /// <summary>
  /// Result of a one-shot execution of the test host.
  /// </summary>
  internal class ProcessResult {

    private int _ExitCode;
    private string _StdOut;
    private string _StdErr;

    public ProcessResult(int exitCode, string stdOut, string stdErr) {

      _ExitCode = exitCode;
      _StdOut = stdOut;
      _StdErr = stdErr;

    }

    public int ExitCode {
      get {
        return _ExitCode;
      }
    }

    public string StdOut {
      get {
        return _StdOut;
      }
    }

    public string StdErr {
      get {
        return _StdErr;
      }
    }

    /// <summary>
    /// Returns the non-empty stdout lines (without line breaks).
    /// </summary>
    public string[] GetStdOutLines() {

      return SplitLines(_StdOut);

    }

    /// <summary>
    /// Splits a text into its non-empty lines.
    /// </summary>
    internal static string[] SplitLines(string text) {

      List<string> lines = new List<string>();

      using (StringReader reader = new StringReader(text)) {
        string line = reader.ReadLine();
        while (line != null) {
          if (line.Length > 0) {
            lines.Add(line);
          }
          line = reader.ReadLine();
        }
      }

      return lines.ToArray();

    }

  }

  /// <summary>
  /// Starts the test host EXE (UJMW.CommandLineTestHost) directly via System.Diagnostics.Process,
  /// to verify the raw wire behavior of the server side (CommandLineWrapper).
  /// </summary>
  internal static class TestHostRunner {

    private const string _HostProcessName = "UJMW.CommandLineTestHost";

    private const int _MaxWaitMilliseconds = 30000;

    /// <summary>
    /// Full path of the test host EXE (copied to the test output by the project reference).
    /// </summary>
    public static string ExePath {
      get {
        return Path.Combine(AppContext.BaseDirectory, _HostProcessName + ".exe");
      }
    }

    /// <summary>
    /// Kills all test host processes which might be left over by a failed (hanging) test.
    /// </summary>
    public static void KillLeftOverHosts() {

      foreach (Process process in Process.GetProcessesByName(_HostProcessName)) {
        try {
          process.Kill();
        }
        catch (InvalidOperationException) {
          //already exited
        }
        process.Dispose();
      }

    }

    /// <summary>
    /// Executes the test host once with the given arguments (one-shot mode).
    /// </summary>
    public static ProcessResult RunOneShot(params string[] args) {

      ProcessStartInfo psi = CreateStartInfo(false);
      foreach (string arg in args) {
        psi.ArgumentList.Add(arg);
      }

      using (Process process = Process.Start(psi)) {

        Task<string> stdOutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stdErrTask = process.StandardError.ReadToEndAsync();

        if (!process.WaitForExit(_MaxWaitMilliseconds)) {
          process.Kill();
          throw new TimeoutException("The test host did not terminate.");
        }

        return new ProcessResult(process.ExitCode, stdOutTask.Result, stdErrTask.Result);

      }

    }

    /// <summary>
    /// Starts the test host without arguments (stdio mode), writes the given lines to stdin,
    /// optionally sends 'STOP' (otherwise stdin is closed = EOF) and collects all output.
    /// </summary>
    public static ProcessResult RunStdIoSession(string[] inputLines, bool terminateWithStop) {

      ProcessStartInfo psi = CreateStartInfo(true);

      using (Process process = Process.Start(psi)) {

        Task<string> stdOutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stdErrTask = process.StandardError.ReadToEndAsync();

        foreach (string line in inputLines) {
          process.StandardInput.WriteLine(line);
        }

        if (terminateWithStop) {
          process.StandardInput.WriteLine("STOP");
          process.StandardInput.Flush();
        }
        else {
          process.StandardInput.Close();
        }

        if (!process.WaitForExit(_MaxWaitMilliseconds)) {
          process.Kill();
          throw new TimeoutException("The test host did not terminate.");
        }

        return new ProcessResult(process.ExitCode, stdOutTask.Result, stdErrTask.Result);

      }

    }

    private static ProcessStartInfo CreateStartInfo(bool redirectStdIn) {

      ProcessStartInfo psi = new ProcessStartInfo();
      psi.FileName = ExePath;
      psi.UseShellExecute = false;
      psi.CreateNoWindow = true;
      psi.RedirectStandardInput = redirectStdIn;
      psi.RedirectStandardOutput = true;
      psi.RedirectStandardError = true;
      psi.StandardOutputEncoding = Encoding.UTF8;
      psi.StandardErrorEncoding = Encoding.UTF8;

      if (redirectStdIn) {
        psi.StandardInputEncoding = new UTF8Encoding(false);
      }

      return psi;

    }

  }

}
