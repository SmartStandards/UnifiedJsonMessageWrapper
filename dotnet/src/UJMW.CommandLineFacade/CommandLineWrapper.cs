using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;

namespace UJMW.CommandLineFacade {

  /// <summary>
  /// A wrapper for registering services and invoking their methods via command line.  
  /// </summary>
  public class CommandLineWrapper {

    // Cache for service factories by type
    private static readonly ConcurrentDictionary<Type, Delegate> _ServiceFactories =
      new ConcurrentDictionary<Type, Delegate>();

    // Method cache: maps method name to (service type, MethodInfo)
    private static readonly ConcurrentDictionary<string, (Type ServiceType, MethodInfo Method)> _MethodCache =
      new ConcurrentDictionary<string, (Type, MethodInfo)>();

    /// <summary>
    /// Registers a service type with its factory function. 
    /// </summary>
    /// <typeparam name="TServiceType"></typeparam>
    /// <param name="serviceFactory"></param>
    public static void RegisterService<TServiceType>(Func<TServiceType> serviceFactory) {
      _ServiceFactories[typeof(TServiceType)] = serviceFactory;
      RebuildMethodCache();
    }

    private static void RebuildMethodCache() {
      _MethodCache.Clear();

      foreach (var kvp in _ServiceFactories) {
        Type serviceType = kvp.Key;
        MethodInfo[] methods = serviceType.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);

        foreach (MethodInfo method in methods) {
          // If overloaded, use "MethodName|ParamType1,ParamType2" as key
          var paramTypes = method.GetParameters();
          var methodKey = paramTypes.Length == 0
            ? method.GetNameOrOverride(false)
            : $"{method.GetNameOrOverride(false)}|{string.Join(",", paramTypes.Select(p => p.ParameterType.FullName))}";

          _MethodCache[methodKey] = (serviceType, method);
        }
      }
    }

    /// <summary>
    /// Gets the registered service factory for the specified service type.
    /// </summary>
    /// <typeparam name="TServiceType"></typeparam>
    /// <returns></returns>
    public static Func<TServiceType> GetServiceFactory<TServiceType>() {
      if (_ServiceFactories.TryGetValue(typeof(TServiceType), out var factory)) {
        return factory as Func<TServiceType>;
      }
      return null;
    }

    /// <summary>
    /// Invokes a registered service method by name with parameters provided as a JSON string.
    /// </summary>
    /// <param name="methodName"></param>
    /// <param name="paramsJson"></param>
    /// <returns></returns>
    /// <exception cref="MissingMethodException"></exception>
    /// <exception cref="ArgumentException"></exception>
    public static object InvokeServiceMethod(string methodName, string paramsJson) {

      // Find all candidate methods by name
      var candidates = _MethodCache
        .Where(kvp => kvp.Key.StartsWith(methodName + "|") || kvp.Key == methodName)
        .Select(kvp => kvp.Value)
        .ToList();

      if (candidates.Count == 0)
        throw new MissingMethodException($"Method '{methodName}' not found.");

      // Parse JSON to dictionary
      JObject paramObj = null;
      Dictionary<string, string> underscoreDict = null;

      if (string.IsNullOrWhiteSpace(paramsJson)) {
        paramObj = new JObject();
      }
      else {
        try {
          paramObj = JObject.Parse(paramsJson);
          // Extract special property "_" if present and is an object
          if (paramObj.TryGetValue("_", out var underscoreValue) && underscoreValue.Type == JTokenType.Object) {
            var tempDict = (JObject)underscoreValue;
            underscoreDict = tempDict.Properties().ToDictionary(
              p => p.Name,
              p => p.Value.Type == JTokenType.String ? p.Value.ToString() : p.Value.ToString(Formatting.None)
            );
          }
        }
        catch {
          paramObj = new JObject();
        }
      }

      foreach (var (serviceType, method) in candidates) {
        var paramInfos = method.GetParameters();
        var orderedParams = new object[paramInfos.Length];
        bool conversionFailed = false;

        for (int i = 0; i < paramInfos.Length; i++) {
          var paramInfo = paramInfos[i];
          if (paramInfo.IsOut) {
            // For out parameters, create an instance of the parameter type
            orderedParams[i] = GetDefault(paramInfo.ParameterType);
            continue;
          }
          if (!paramObj.TryGetValue(paramInfo.Name, StringComparison.OrdinalIgnoreCase, out var jsonValue)) {
            // Parameter missing in JSON
            if (paramInfo.HasDefaultValue) {
              orderedParams[i] = paramInfo.DefaultValue;
              continue;
            }
            conversionFailed = true;
            break;
          }
          try {
            orderedParams[i] = jsonValue.ToObject(paramInfo.ParameterType);
          }
          catch {
            conversionFailed = true;
            break;
          }
        }
        if (conversionFailed)
          continue;

        if (underscoreDict != null) {
          UjmwHostConfiguration.GetRequestSideChannelConfiguration(serviceType)?.ProcessingMethod?.Invoke(
            method, underscoreDict
          );
        }

        var factory = _ServiceFactories[serviceType];
        var serviceInstance = factory.DynamicInvoke();
        object result = null;
        try {
          result = method.Invoke(serviceInstance, orderedParams);
        }
        catch (Exception ex) {
          var resultDictError = new Dictionary<string, object> {
            { "return", null },
            { "fault", $"{ex.Message}" + (ex.InnerException == null ? "" : ex.InnerException.Message) }
          };

          for (int i = 0; i < paramInfos.Length; i++) {
            var paramInfo = paramInfos[i];
            if (paramInfo.IsOut || paramInfo.ParameterType.IsByRef) {
              resultDictError[paramInfo.Name] = paramInfo.DefaultValue;
            }
          }
          return resultDictError;
        }

        // Collect out/ref parameter values
        var outParams = new Dictionary<string, object>();
        for (int i = 0; i < paramInfos.Length; i++) {
          var paramInfo = paramInfos[i];
          if (paramInfo.IsOut || paramInfo.ParameterType.IsByRef) {
            outParams[paramInfo.Name] = orderedParams[i];
          }
        }

        // If there are out/ref parameters, return both result and out values
        var resultDict = new Dictionary<string, object> {
          { "return", result },
          { "fault", null },
        };

        // Dynamically create an object with a property for Result and one for each out/ref parameter
        foreach (var kvp in outParams)
          resultDict[kvp.Key] = kvp.Value;
        return resultDict;

      }

      throw new ArgumentException($"No suitable overload for method '{methodName}' with provided parameters.");
    }

    /// <summary>
    /// Invokes a registered service method from command line arguments.
    /// </summary>
    /// <param name="args"></param>
    public static void InvokeFromCommandLine(string[] args) {
      Console.OutputEncoding = Encoding.UTF8;
      if (args.Length < 1) {
        ProcessStdIn();
        return;
      }
      var methodName = args[0];
      var paramsJson = args.Length > 1 ? args[1] : "{}";
      try {
        var result = InvokeServiceMethod(methodName, paramsJson);
        if (result != null) {
          Console.WriteLine(JsonConvert.SerializeObject(result));
        }
      }
      catch (Exception ex) {
        Console.WriteLine($"Error: {ex.Message}");

      }
    }

    /// <summary>
    /// Processes multiple method invocations from standard input concurrently.
    /// </summary>
    public static void ProcessStdIn() {
      Console.OutputEncoding = Encoding.UTF8;
      string line;
      var tasks = new List<Task>();
      while ((line = Console.ReadLine()) != null) {
        if (string.IsNullOrWhiteSpace(line))
          continue;
        if (line.Trim().Equals("STOP", StringComparison.OrdinalIgnoreCase))
          break;

        // Parse: methodName [paramsJson] [#taskId]
        string methodName;
        string paramsJson;
        string taskId;
        ParseStdInRequestLine(line, out methodName, out paramsJson, out taskId);

        // Start each invocation in a separate task
        var task = Task.Run(() => {
          try {
            var result = InvokeServiceMethod(methodName, paramsJson);
            var output = result != null ? JsonConvert.SerializeObject(result) : string.Empty;
            if (!string.IsNullOrEmpty(taskId)) {
              Console.WriteLine($"{taskId} {output}");
            }
            else {
              Console.WriteLine(output);
            }
          }
          catch (Exception ex) {
            var errorMsg = $"Error: {ex.Message}";
            if (!string.IsNullOrEmpty(taskId)) {
              Console.WriteLine($"{taskId} {errorMsg}");
            }
            else {
              Console.WriteLine(errorMsg);
            }
          }
        });
        tasks.Add(task);
      }
      Task.WaitAll(tasks.ToArray());
    }

    /// <summary>
    /// Parses a request line of the stdio protocol: 'methodName [paramsJson] [#taskId]'.
    /// A trailing '#...' fragment is only taken as task id, if it cannot be a part of the JSON
    /// (a fragment taken from inside the JSON object always contains at least its closing '}').
    /// This keeps every previously valid syntax (including '{...}#taskId' without whitespace),
    /// but prevents a '#' inside of JSON string values from being misinterpreted (debt D-02).
    /// </summary>
    internal static void ParseStdInRequestLine(string line, out string methodName, out string paramsJson, out string taskId) {

      paramsJson = "{}";
      taskId = null;

      int firstSpace = line.IndexOf(' ');

      if (firstSpace < 0) {
        // Only method name
        methodName = line.Trim();
        return;
      }

      methodName = line.Substring(0, firstSpace).Trim();

      int lastHash = line.LastIndexOf('#');
      bool hasTaskId = false;

      if (lastHash > firstSpace) {
        string candidate = line.Substring(lastHash);
        if (candidate.IndexOf('}') < 0 && candidate.IndexOf('"') < 0) {
          hasTaskId = true;
        }
      }

      if (hasTaskId) {
        taskId = line.Substring(lastHash).Trim();
        paramsJson = line.Substring(firstSpace + 1, lastHash - firstSpace - 1).Trim();
      }
      else {
        // No taskId, everything after first space is paramsJson
        paramsJson = line.Substring(firstSpace + 1).Trim();
      }

      if (string.IsNullOrEmpty(paramsJson)) {
        paramsJson = "{}";
      }

    }

    // Helper to get default value for a type
    private static object GetDefault(Type type) {
      if (type.IsValueType) return Activator.CreateInstance(type);
      return null;
    }

  }

}
