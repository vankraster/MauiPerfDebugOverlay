using MauiPerfDebugOverlay.Models.Internal;
using System.Diagnostics.Metrics; 
namespace MauiPerfDebugOverlay.Services
{
    public class DiagnosticsListener : IDisposable
    {
        private static readonly Lazy<DiagnosticsListener> _instance = new(() => new DiagnosticsListener());
        public static DiagnosticsListener Instance => _instance.Value;

        private readonly MeterListener _listener;
        private readonly System.Timers.Timer _observableTimer;

        private readonly List<NetworkMetric> _networkMetrics = new();
        private readonly Lock _lockNetwork = new();

        // Running HTTP totals for the summary on the General tab (the list above keeps only the last 100 entries).
        private long _httpRequests;
        private long _httpErrors;
        private double _httpTotalDurationMs;
        private long _httpActiveRequests;

        private readonly Dictionary<string, object> _metricsExceptions = new();
        private readonly Lock _lockExceptions = new();

        private readonly Dictionary<string, object> _metrics = new();
        private readonly Lock _lock = new();


        private static readonly HashSet<string> _ignoredHosts = new(StringComparer.OrdinalIgnoreCase)
        {
            "api.nuget.org",
            "generativelanguage.googleapis.com"
        };

        /// <summary>
        /// Raised whenever the metrics collection changes.
        /// Arguments: action type ("Add" or "Clear"), metric key, metric value (if applicable).
        /// </summary>
        public event Action<string, string?, object?>? CollectionChanged;

        public event Action<string, string?, object?>? CollectionNetworkChanged;

        public DiagnosticsListener(double observableIntervalMs = 500)
        {
            _listener = new MeterListener();

            // Activează pentru toate instrumentele deja existente
            //foreach (var meter in Meter.GetAllMeters())
            //{
            //    foreach (var instrument in meter.Instruments)
            //    {
            //        _listener.EnableMeasurementEvents(instrument);
            //    }
            //}


            _listener.InstrumentPublished += (instrument, l) =>
            {
                l.EnableMeasurementEvents(instrument);
            };

            //byte
            _listener.SetMeasurementEventCallback<byte>((inst, value, tags, state) =>
               Store(inst.Name, value, tags));

            // int
            _listener.SetMeasurementEventCallback<int>((inst, value, tags, state) =>
                Store(inst.Name, value, tags));

            // float
            _listener.SetMeasurementEventCallback<float>((inst, value, tags, state) =>
                Store(inst.Name, value, tags));

            // double
            _listener.SetMeasurementEventCallback<double>((inst, value, tags, state) =>
                Store(inst.Name, value, tags));

            // decimal
            _listener.SetMeasurementEventCallback<decimal>((inst, value, tags, state) =>
                Store(inst.Name, value, tags));

            //short
            _listener.SetMeasurementEventCallback<short>((inst, value, tags, state) =>
               Store(inst.Name, value, tags));

            // long
            _listener.SetMeasurementEventCallback<long>((inst, value, tags, state) =>
                Store(inst.Name, value, tags));

            _listener.Start();

            _observableTimer = new System.Timers.Timer(observableIntervalMs);
            _observableTimer.Elapsed += (s, e) => _listener.RecordObservableInstruments();
            _observableTimer.Start();
        }

        private void Store(string metricName, object value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
        {
            if (metricName.StartsWith("dotnet.exceptions"))
            {
                if (tags.Length == 0)
                {
                    using (_lockExceptions.EnterScope())
                        _metricsExceptions[metricName] = value;

                    CollectionChanged?.Invoke("Add", metricName, value);
                    return;
                }

                foreach (var tag in tags)
                {
                    //var tagKey = $"{metricName}:{tag.Key}={tag.Value}";

                    using (_lockExceptions.EnterScope())
                        _metricsExceptions[tag.Value?.ToString() ?? "NO TAG VALUE"] = value;

                    CollectionChanged?.Invoke("Add", tag.Key, value);
                }
            }
            else if (metricName.StartsWith("http.client") || metricName.StartsWith("dns"))
            {
                // verificăm tag-urile înainte să adăugăm metrica
                if (ShouldIgnoreRequest(tags))
                    return;

                // Stochează și în lista de rețea pentru analiză ulterioară
                using (_lockNetwork.EnterScope())
                {
                    UpdateHttpSummary(metricName, value, tags);

                    _networkMetrics.Insert(0, new NetworkMetric
                    {
                        Name = metricName,
                        Value = value,
                        Tags = tags.ToArray(),
                        Timestamp = DateTime.Now
                    });

                    // Păstrează doar ultimele 100 de intrări
                    if (_networkMetrics.Count > 100)
                    {
                        _networkMetrics.RemoveAt(_networkMetrics.Count - 1);
                    }
                }

                CollectionNetworkChanged?.Invoke("Add", metricName, value);
            }
            else
            {
                if (tags.Length == 0)
                {
                    using (_lock.EnterScope())
                        _metrics[metricName] = value;

                    CollectionChanged?.Invoke("Add", metricName, value);
                    return;
                }

                foreach (var tag in tags)
                {
                    var tagKey = $"{metricName}:{tag.Key}={tag.Value}";

                    using (_lock.EnterScope())
                        _metrics[tagKey] = value;

                    CollectionChanged?.Invoke("Add", tagKey, value);
                }
            }
        }

        // Called under _lockNetwork.
        private void UpdateHttpSummary(string metricName, object value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
        {
            if (metricName == "http.client.request.duration")
            {
                _httpRequests++;
                _httpTotalDurationMs += Convert.ToDouble(value) * 1000.0; // reported in seconds

                foreach (var tag in tags)
                {
                    bool failed = tag.Key == "error.type" ||
                                  (tag.Key == "http.response.status_code" && tag.Value != null && Convert.ToInt32(tag.Value) >= 400);
                    if (failed)
                    {
                        _httpErrors++;
                        break;
                    }
                }
            }
            else if (metricName == "http.client.active_requests")
            {
                // UpDownCounter: +1 when a request starts, -1 when it ends.
                _httpActiveRequests += Convert.ToInt64(value);
            }
        }

        /// <summary>
        /// Totals since startup: completed requests, failed requests (error or status code >= 400),
        /// average duration in ms, and requests in flight.
        /// </summary>
        public (long Requests, long Errors, double AvgDurationMs, long Active) GetNetworkSummary()
        {
            using (_lockNetwork.EnterScope())
            {
                double avg = _httpRequests > 0 ? _httpTotalDurationMs / _httpRequests : 0;
                return (_httpRequests, _httpErrors, avg, Math.Max(0, _httpActiveRequests));
            }
        }

        private bool ShouldIgnoreRequest(ReadOnlySpan<KeyValuePair<string, object?>> tags)
        {
            foreach (var tag in tags)
            {
                if (tag.Value is string value)
                {
                    // verificăm dacă vreun host din listă apare în valoare
                    foreach (var ignored in _ignoredHosts)
                    {
                        if (value.Contains(ignored, StringComparison.OrdinalIgnoreCase))
                            return true;
                    }
                }
            }
             
            //foreach (var tag in tags)
            //{
            //    if (tag.Key == "http.url" && tag.Value is string url)
            //    {
            //        // Ignoră toate request-urile către nuget.org
            //        if (url.Contains("api.nuget.org", StringComparison.OrdinalIgnoreCase))
            //            return true;
            //    }

            //    if (tag.Key == "server.address" && tag.Value is string host)
            //    {
            //        if (host.Equals("api.nuget.org", StringComparison.OrdinalIgnoreCase))
            //            return true;
            //    }

            //    if (tag.Key == "dns.question.name" && tag.Value is string dns)
            //    {
            //        if (dns.Equals("api.nuget.org", StringComparison.OrdinalIgnoreCase))
            //            return true;
            //    }
            //}

            return false;
        }

        public object? GetValue(string key)
        {
            using (_lock.EnterScope())
            {
                return _metrics.TryGetValue(key, out var value) ? value : null;
            }
        }

        public IReadOnlyDictionary<string, object> GetAll()
        {
            using (_lock.EnterScope())
            {
                return new Dictionary<string, object>(_metrics);
            }
        }

        public IReadOnlyDictionary<string, object> GetAllExceptions()
        {
            using (_lockExceptions.EnterScope())
            {
                return new Dictionary<string, object>(_metricsExceptions);
            }
        }

        public IReadOnlyList<NetworkMetric> GetAllNetwork()
        {
            using (_lockNetwork.EnterScope())
            {
                return new List<NetworkMetric>(_networkMetrics);
            }
        }

        public void CollapseExpandNetwork(int key)
        {
            using (_lockNetwork.EnterScope())
            {
                var metric = _networkMetrics.FirstOrDefault(m => m.Id == key);
                if (metric != null)
                {
                    metric.IsExpanded = !metric.IsExpanded;
                }
            }
        }


        public void Dispose()
        {
            _observableTimer?.Stop();
            _observableTimer?.Dispose();
            _listener?.Dispose();
        }

        public int Count()
        {
            // Read under the same locks used by the writers: Dictionary is not safe for concurrent read/write.
            int metrics, exceptions;
            using (_lock.EnterScope())
                metrics = _metrics.Count;
            using (_lockExceptions.EnterScope())
                exceptions = _metricsExceptions.Count;

            return (metrics > 0 ? metrics + 1 : 0) +
                   (exceptions > 0 ? exceptions + 1 : 0);
        }



        internal double NewHeight()
        {
            double height = 0;
            using (_lockNetwork.EnterScope())
            {
                if (_networkMetrics.Count == 0)
                    return 36;

                int count = _networkMetrics.Count + 1; // +1 pentru titlu/section header

                height = count * 36;

                // adaugă numărul de tag-uri pentru fiecare metrică expandată
                int countTags = _networkMetrics
                      .Where(m => m.IsExpanded && m.Tags != null)
                      .Sum(m => m.Tags.Length);


                height += 36 * countTags;
            }

            return height + 20;
        }
    }
}
