#nullable enable
using System;
using AnoMech.Control;
using AnoMech.Core.Game;

namespace AnoMech.Scenarios;

internal sealed record LocalDutyRegistration(string Id, Func<Game, IControlDuty> Create,
    bool Visible = true, bool Last = false, string? PanelName = null, Func<string?, bool>? RequiresEquipped100 = null);
