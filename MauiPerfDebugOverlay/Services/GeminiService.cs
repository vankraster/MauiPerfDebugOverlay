using MauiPerfDebugOverlay.Models.Internal;
using MauiPerfDebugOverlay.Utils;
using System.Globalization;
using System.Text.Json;

namespace MauiPerfDebugOverlay.Services
{
    internal class GeminiService
    {
        private static GeminiService? _instance;
        public static GeminiService Instance => _instance ??= new GeminiService();

        public event Action<string>? ResponseChanged;

        private static readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromSeconds(60) };

        // Incremented per request so a slow, older answer never overwrites a newer one.
        private int _requestVersion;

        public string LastAnalyzerResponse { private set; get; } = string.Empty;

        private GeminiService() { }

        private void Publish(string text)
        {
            LastAnalyzerResponse = text;
            ResponseChanged?.Invoke(text);
        }

        /// <summary>
        /// Shows <paramref name="waitingMessage"/>, sends <paramref name="prompt"/> and publishes the answer.
        /// Never throws: callers fire and forget from UI event handlers, where an exception would crash the app.
        /// </summary>
        private async Task AskAsync(string waitingMessage, string prompt)
        {
            int version = Interlocked.Increment(ref _requestVersion);
            Publish(waitingMessage);

            string result;
            try
            {
                result = await GetResponseAsync(prompt).ConfigureAwait(false);
            }
            catch (TaskCanceledException)
            {
                result = "Error: the Gemini request timed out.";
            }
            catch (Exception ex)
            {
                result = $"Error: could not reach Gemini ({ex.GetType().Name}: {ex.Message})";
            }

            if (version == Volatile.Read(ref _requestVersion))
                Publish(result);
        }

        private static async Task<string> GetResponseAsync(string prompt)
        {
            var options = MauiPerfDebugOverlay.Extensions.PerformanceDebugOverlayExtensions.PerformanceOverlayOptions;
            if (string.IsNullOrWhiteSpace(options.GeminiAPIKey))
                return "Error: no Gemini API key configured (PerformanceOverlayOptions.GeminiAPIKey).";

            var requestBody = new
            {
                contents = new[] { new { parts = new[] { new { text = prompt } } } }
            };

            var model = string.IsNullOrWhiteSpace(options.GeminiModel) ? "gemini-3.8-flash" : options.GeminiModel.Trim();
            using var request = new HttpRequestMessage(HttpMethod.Post,
                $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(model)}:generateContent");

            request.Headers.Add("X-goog-api-key", options.GeminiAPIKey);
            request.Content = new StringContent(JsonSerializer.Serialize(requestBody),
                                                System.Text.Encoding.UTF8,
                                                "application/json");

            using var response = await _httpClient.SendAsync(request).ConfigureAwait(false);
            var responseContent = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
                return $"Error: {(int)response.StatusCode} {response.StatusCode}, {responseContent}";

            return ExtractText(responseContent);
        }

        // The response can lack candidates (e.g. blocked by safety filters) or parts; never throw on that.
        private static string ExtractText(string json)
        {
            try
            {
                using var document = JsonDocument.Parse(json);
                var root = document.RootElement;

                if (root.TryGetProperty("candidates", out var candidates) &&
                    candidates.ValueKind == JsonValueKind.Array &&
                    candidates.GetArrayLength() > 0 &&
                    candidates[0].TryGetProperty("content", out var content) &&
                    content.TryGetProperty("parts", out var parts) &&
                    parts.ValueKind == JsonValueKind.Array)
                {
                    var text = string.Concat(parts.EnumerateArray()
                        .Select(p => p.TryGetProperty("text", out var t) ? t.GetString() : null));

                    if (!string.IsNullOrWhiteSpace(text))
                        return text;
                }

                if (root.TryGetProperty("promptFeedback", out var feedback) &&
                    feedback.TryGetProperty("blockReason", out var reason))
                    return $"Gemini blocked the request: {reason.GetString()}";

                return "No response text found.";
            }
            catch (JsonException)
            {
                return "Error: Gemini returned an unreadable response.";
            }
        }

        internal Task AskForTreeNode(TreeNode clickedNode)
        {

            string serializedTree = TreeNode.SerializeTree(clickedNode);

            string treePrompt = $@" I have a XAML subtree from a .NET MAUI page.
                    {CultureInfo.CurrentCulture.GetCultureDetailsForAI()}

                    Please analyze this subtree for potential issues, but follow these rules:

                    1. Performance: Identify only CLEAR performance bottlenecks based on SelfMs/HandlerChanged timings.
                    2. Structural/Layout: Identify only CLEAR structural/layout problems, e.g., excessive nesting, inappropriate layout usage, or patterns that could degrade performance or maintainability.
                    3. Properties: Also review explicitly set properties for potential misuse (e.g., conflicting options, unnecessary settings). If none, say ""No clear issues detected"".
                    4. If there are no real issues in a category, just say ""No clear issues detected"" for that category.
                    5. Avoid inventing problems or giving generic optimization tips. Only mention real, observable concerns.
                    6. Give a brief, structured answer.

                    Subtree details:
                    {serializedTree} ";

            return AskAsync("Waiting the response from Gemini while analyzing node: " + clickedNode.Name, treePrompt);
        }
         
        internal Task AskForNetworkMetrics(List<NetworkMetric> selectedData)
        {
            if (selectedData == null || selectedData.Count == 0)
                return Task.CompletedTask;


            // Serializăm datele rețelei într-un format text clar
            var serialized = string.Join("\n", selectedData.Select(m =>
            {
                string tags = (m.Tags != null && m.Tags.Length > 0)
                    ? string.Join(", ", m.Tags.Select(t => $"{t.Key}={t.Value}"))
                    : "no-tags";

                return $"[{m.Timestamp:HH:mm:ss.fff}] {m.Name} = {m.Value} (Tags: {tags})";
            }));

            string networkPrompt = $@"I have collected some .NET runtime network metrics.
                                            {CultureInfo.CurrentCulture.GetCultureDetailsForAI()}
                                    Please analyze these metrics for potential **real issues**, following these strict rules:

                                    1. Performance: Identify only CLEAR network performance problems (e.g., DNS resolution delays, repeated failures, unusually long response times, high error rates).
                                    2. Patterns: Highlight only OBSERVABLE patterns or anomalies (e.g., spikes, repetitive retries, abnormal values).
                                    3. Avoid guessing or inventing causes that are not visible in the data. Do not give generic networking tips.
                                    4. If no real problems are evident, explicitly state: ""No clear issues detected"".
                                    5. Answer briefly and in a structured format (Performance, Patterns, Other).

                                    Here are the collected metrics: 
                                    {serialized}";

            return AskAsync("Waiting the response from Gemini while analyzing selected network metrics...", networkPrompt);
        }

        internal Task AskForMetrics(IReadOnlyDictionary<string, object> allMetrics)
        {
            if (allMetrics == null || allMetrics.Count == 0)
                return Task.CompletedTask;


            var serialized = string.Join("\n", allMetrics.Select(m =>
                $"{m.Key.Replace("dotnet.", "")} = {m.Value}"));

            string prompt = $@"I have collected some .NET runtime metrics.
                            {CultureInfo.CurrentCulture.GetCultureDetailsForAI()}
                      Please analyze these metrics for potential **real issues**, following these strict rules:

                      1. Performance: Identify only CLEAR performance problems or anomalies that are visible in the values.
                      2. Patterns: Highlight only OBSERVABLE patterns or outliers (e.g., unusually high counts, abnormal spikes).
                      3. Avoid guessing causes or giving generic optimization advice. Focus only on what is visible in the data.
                      4. If no real problems are evident, explicitly state: ""No clear issues detected"".
                      5. Give a brief, structured answer (Performance, Patterns, Other).

                      Here are the collected metrics:
                      {serialized}";

            return AskAsync("Waiting the response from Gemini while analyzing all collected metrics...", prompt);
        }

        /// <summary>
        /// Analysis of the whole app: current values, 2-minute trend and navigation history (see PerformanceReport).
        /// </summary>
        internal Task AskForPerformanceReport(string report)
        {
            string prompt = $@"I have a performance report from a .NET MAUI app, collected by an in-app performance overlay.
                            {CultureInfo.CurrentCulture.GetCultureDetailsForAI()}
                      It contains the current values, the min / avg / max over the last minutes, and the page navigation history
                      (load time, memory before and after, element count and tree depth for each page).

                      Please analyze it for **real issues**, following these strict rules:

                      1. Performance: Identify only CLEAR problems visible in the values (e.g. low FPS or high jank, GC pauses,
                         thread pool queue growing (starvation), many exceptions per second, slow page loads, heavy pages).
                      2. Memory: Point out memory that keeps growing across navigations, and any leaked pages (pages still in memory
                         after they left the navigation stack), with the usual causes for them.
                      3. Correlations: Mention only relations that the data supports (e.g. high allocation rate together with GC pauses and jank).
                      4. Avoid generic advice. If nothing is wrong in a category, say ""No clear issues detected"".
                      5. Answer briefly, structured as: Performance, Memory, Pages, Recommendations (most important first).

                      Report:
                      {report}";

            return AskAsync("Waiting the response from Gemini while analyzing the performance report...", prompt);
        }

        internal Task AskForSingleMetric(string key, object value)
        {

            string prompt = $@"I have a single .NET runtime metric.
                            {CultureInfo.CurrentCulture.GetCultureDetailsForAI()}
                      Please analyze this metric for potential **real issues**, following these strict rules:

                      1. Performance: Identify only CLEAR problems observable from this value.
                      2. Avoid inventing causes or giving generic tips. Only mention what is directly observable.
                      3. If no issues are evident, explicitly state: ""No clear issues detected"".
                      4. Keep the answer short and structured.

                      Metric detail:
                      {key.Replace("dotnet.", "")} = {value}";

            return AskAsync($"Waiting the response from Gemini while analyzing metric: {key}", prompt);
        }

    }
}
