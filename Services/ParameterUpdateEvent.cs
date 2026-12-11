using System;
using Autodesk.Revit.UI;
using SmartSchedule.Models;
using Autodesk.Revit.DB;

namespace SmartSchedule.Services;

public sealed class ParameterUpdateRequest
{
    public Document Document { get; init; } = null!;
    public BuiltInCategory Category { get; init; }
    public string KeyColumn { get; init; } = "Mark";
    public System.Collections.Generic.List<ParameterMappingItem> Mappings { get; init; } = new();
    public SpreadsheetPreviewData Data { get; init; } = null!;
}

public sealed class ParameterUpdateBatchRequest
{
    public System.Collections.Generic.List<ParameterUpdateRequest> Requests { get; init; } = new();
}

public sealed class ParameterUpdateEventHandler : IExternalEventHandler
{
    private readonly ScheduleService _scheduleService = new();
    public ParameterUpdateRequest? Request { get; set; }
    public ParameterUpdateBatchRequest? BatchRequest { get; set; }
    public string ResultMessage { get; private set; } = string.Empty;
    public event EventHandler? Completed;

    public void Execute(UIApplication app)
    {
        var requests = new System.Collections.Generic.List<ParameterUpdateRequest>();
        if (BatchRequest != null) requests.AddRange(BatchRequest.Requests);
        else if (Request != null) requests.Add(Request);

        if (requests.Count == 0)
        {
            ResultMessage = "No parameter update request was provided.";
            Completed?.Invoke(this, EventArgs.Empty);
            return;
        }

        var messages = new System.Collections.Generic.List<string>();
        foreach (var request in requests)
        {
            var result = _scheduleService.SyncElementParameters(
                request.Document,
                request.Category,
                request.KeyColumn,
                request.Mappings,
                request.Data);
            messages.Add(result.Message);
        }

        ResultMessage = string.Join(" | ", messages);
        Completed?.Invoke(this, EventArgs.Empty);
    }

    public string GetName() => "SmartSchedule Parameter Update";
}
