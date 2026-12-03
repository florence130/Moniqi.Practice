using System;
using System.Collections.Generic;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.LayoutEngine;
using FFXIVClientStructs.FFXIV.Client.System.Scheduler;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.Graphics.Environment;
using AnoMech.Core.Native.Implementations.Interop;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Core.Native.Implementations;

internal static unsafe class SceneLoadObservation
{
    public static object Capture()
    {
        const string scope = "Read-only engine fields and layout instances; neither proves visible pixels or visual acceptance.";
        if (!Plugin.Framework.IsInFrameworkUpdateThread)
            return new { Available = false, Reason = "Framework thread required", Scope = scope };
        var scheduler = ScheduleManagement.StaticAddressPointers.ppInstance == null ||
            ScheduleManagement.MemberFunctionPointers.IsCutScenePlaying == null ? null : ScheduleManagement.Instance();
        var cutscene = scheduler == null ? null : new
        {
            Playing = scheduler->IsCutScenePlaying(),
            ControllerRow = scheduler->CutSceneController == null ? (uint?)null : scheduler->CutSceneController->CutsceneId,
        };
        var main = GameMain.Instance();
        var world = LayoutWorld.Instance();
        var layout = world == null ? null : world->ActiveLayout;
        var weather = WeatherManager.Instance();
        var environment = EnvManager.Instance();
        var environmentSpace = environment == null ? null : environment->EnvSpace;
        var environmentLocation = environmentSpace == null ? null : environmentSpace->EnvLocation;
        var eventFramework = EventFramework.Instance();
        var instanceDirector = eventFramework == null ? null : eventFramework->GetInstanceContentDirector();
        object? directorState = instanceDirector == null ? null : new
        {
            EventId = (uint)instanceDirector->GetEventId(), ContentId = instanceDirector->ContentId,
            Sequence = instanceDirector->Sequence, ContentFlags = instanceDirector->ContentFlags, ContentTypeRowId = instanceDirector->ContentTypeRowId,
            ContentTimeLeft = instanceDirector->ContentTimeLeft,
        };
        object? environmentState = environment == null ? null : new
        {
            DayTimeSeconds = environment->DayTimeSeconds, ActiveTransitionTime = environment->ActiveTransitionTime,
            CurrentTransitionTime = environment->CurrentTransitionTime, TransitionProgress = environment->TransitionProgress,
            HasScene = environment->EnvScene != null, HasSpace = environment->EnvSpace != null,
            EnvironmentSet = environmentSpace == null || environmentSpace->EnvSetResourceHandle == null ? null : new
            {
                Path = environmentSpace->EnvSetResourceHandle->FileName.ToString(),
                LoadState = environmentSpace->EnvSetResourceHandle->LoadState,
                ReadState = environmentSpace->EnvSetResourceHandle->ReadState,
            },
            Lighting = environmentLocation == null ? null : new
            {
                AmbientSetPath = environmentLocation->AmbientSetResource == null ? null : environmentLocation->AmbientSetResource->FileName.ToString(),
                CubemapPath = environmentLocation->EnvironmentCubemapResource == null ? null : environmentLocation->EnvironmentCubemapResource->FileName.ToString(),
            },
        };
        object? weatherSlot = null;
        if (weather != null && weather->WeatherIndex < weather->Weathers.Length)
        {
            var slot = weather->Weathers[weather->WeatherIndex];
            weatherSlot = new { slot.CurrentWeatherId, slot.NextWeatherId, slot.IsCurrentWeatherForced, slot.IsNextWeatherForced };
        }
        var mapEffects = new List<object>();
        if (Plugin.Game.Zone != null && Natives.MapEffects.Loaded)
        {
            var framework = EventFramework.Instance();
            var director = framework == null ? null : framework->DirectorModule.ActiveContentDirector;
            var table = director == null ? null : director->MapEffects;
            if (table != null)
                for (var index = 0; index < table->ItemCount && index < 128; index++)
                {
                    var item = table->Items[index];
                    mapEffects.Add(new { Index = index, item.LayoutId, item.State, item.Flags,
                        SharedGroup = LayoutInstanceDiagnostics.Describe(item.LayoutId),
                        Live = LayoutInstanceDiagnostics.DescribeLive(item.LayoutId) });
                }
        }
        object? gameMain = main == null ? null : new
        {
            CurrentTerritoryTypeId = (uint)main->CurrentTerritoryTypeId,
            TransitionTerritoryTypeId = (uint)main->TransitionTerritoryTypeId,
            TerritoryLoadState = (int)main->TerritoryLoadState,
            TerritoryTransitionState = (int)main->TerritoryTransitionState,
        };
        if (layout == null) return new { Available = false, Reason = "No active layout", Cutscene = cutscene, GameMain = gameMain, Scope = scope };
        var filters = new List<object>();
        foreach (var entry in layout->Filters)
        {
            var filter = entry.Item2.Value;
            if (filter != null) filters.Add(new { Key = filter->Key, TerritoryTypeId = filter->TerritoryTypeId, CfcId = filter->CfcId });
        }
        var layers = new List<object>();
        var arenaModels = new List<object>();
        foreach (var entry in layout->Layers)
        {
            var layer = entry.Item2.Value;
            if (layer == null) continue;
            var instances = 0; var active = 0;
            foreach (var item in layer->Instances)
            {
                var instance = item.Item2.Value;
                if (instance == null) continue;
                instances++;
                if (instance->IsActive) active++;
                if (layout->TerritoryTypeId == 968 && instance->Id.InstanceKey is 8609070 or 8600331 or 8640205 or 8640215 or 8640255)
                {
                    var path = instance->GetPrimaryPath();
                    arenaModels.Add(new { InstanceId = instance->Id.InstanceKey, LayerKey = entry.Item1,
                        AssetPath = path.HasValue ? path.ToString() : "", IsActive = instance->IsActive, HasGraphics = instance->GetGraphics() != null });
                }
            }
            layers.Add(new { Key = entry.Item1, Instances = instances, ActiveInstances = active });
        }
        return new
        {
            Available = true, GameMain = gameMain, Cutscene = cutscene, Scope = scope,
            Director = directorState, Environment = environmentState,
            Weather = new { Current = weather != null ? weather->GetCurrentWeather() : (byte?)null,
                ActiveEnvironment = environment != null ? environment->ActiveWeather : (byte?)null, Slot = weatherSlot },
            MapEffects = mapEffects,
            ArenaModels = arenaModels,
            StableActiveLayout = world->ActiveLayout == layout,
            Layout = new { InitState = (int)layout->InitState, TerritoryTypeId = layout->TerritoryTypeId,
                CfcId = layout->CfcId, LayerFilterKey = layout->LayerFilterKey, Filters = filters, Layers = layers },
            Description = LayoutQuery.DescribeActiveLayers(),
        };
    }
}
