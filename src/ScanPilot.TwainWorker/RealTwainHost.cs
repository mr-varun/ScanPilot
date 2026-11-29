using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using NTwain;
using NTwain.Data;
using ScanPilot.TwainProtocol;

namespace ScanPilot.TwainWorker
{
    /// <summary>Talks to real TWAIN data sources through NTwain.</summary>
    internal sealed class RealTwainHost : IHost
    {
        private readonly MessageWriter _out;

        public RealTwainHost(MessageWriter output) => _out = output;

        public bool Run(TwainRequest request, CancellationToken cancel)
        {
            if (!SelectDsm())
            {
                // No TWAIN manager for this bitness: simply no TWAIN scanners here.
                return true;
            }

            var appId = TWIdentity.Create(DataGroups.Image, new Version(1, 0), "ScanPilot contributors", "ScanPilot", "ScanPilot", "ScanPilot TWAIN helper");
            var session = new TwainSession(appId);
            var rc = session.Open(); // uses NTwain's internal message loop thread
            if (rc != ReturnCode.Success)
            {
                _out.Error("Windows could not start TWAIN (" + rc + ").", rc.ToString());
                return false;
            }

            try
            {
                switch (request.Command)
                {
                    case TwainRequest.List:
                        foreach (var source in session)
                        {
                            _out.Write(new TwainMessage
                            {
                                Type = TwainMessage.Source,
                                Name = source.Name,
                                Manufacturer = source.Manufacturer,
                                ProductFamily = source.ProductFamily,
                            });
                        }

                        return true;

                    case TwainRequest.Caps:
                        return WithSource(session, request, ReadCapabilities);

                    case TwainRequest.Scan:
                        return WithSource(session, request, source => Scan(session, source, request, cancel));

                    default:
                        _out.Error("Unknown command '" + request.Command + "'.", null);
                        return false;
                }
            }
            finally
            {
                try
                {
                    session.Close();
                }
                catch (Exception ex)
                {
                    _out.Log("Closing TWAIN: " + ex.Message);
                }
            }
        }

        /// <summary>
        /// 64-bit needs TWAINDSM.dll. 32-bit prefers TWAINDSM.dll (TWAIN 2) but falls back to the classic
        /// twain_32.dll that Windows ships, which old drivers (and Photoshop 7) use.
        /// </summary>
        private bool SelectDsm()
        {
            var platform = (PlatformInfo)PlatformInfo.Current;
            platform.PreferNewDSM = true;
            if (!platform.DsmExists && !Environment.Is64BitProcess)
            {
                platform.PreferNewDSM = false;
            }

            _out.Log((Environment.Is64BitProcess ? "64" : "32") + "-bit, DSM: " + PlatformInfo.Current.ExpectedDsmPath + " exists=" + PlatformInfo.Current.DsmExists);
            return PlatformInfo.Current.DsmExists;
        }

        private bool WithSource(TwainSession session, TwainRequest request, Func<DataSource, bool> action)
        {
            var source = session.FirstOrDefault(s => s.Name == request.SourceName);
            if (source == null)
            {
                _out.Error("The scanner \"" + request.SourceName + "\" is not available any more. Check it is switched on and connected, then press Refresh.", "NoDS");
                return false;
            }

            var rc = source.Open();
            if (rc != ReturnCode.Success)
            {
                _out.Error(ErrorText.ForStatus(source.Name, source.GetStatus().ConditionCode, "open"), source.GetStatus().ConditionCode.ToString());
                return false;
            }

            try
            {
                return action(source);
            }
            finally
            {
                if (source.IsOpen)
                {
                    source.Close();
                }
            }
        }

        private bool ReadCapabilities(DataSource source)
        {
            var caps = source.Capabilities;
            var message = new TwainMessage { Type = TwainMessage.Capabilities, Flatbed = true };

            Try("resolutions", () =>
            {
                if (caps.ICapXResolution.IsSupported)
                {
                    message.Resolutions = caps.ICapXResolution.GetValues()
                        .Select(v => (int)Math.Round((float)v))
                        .Where(v => v > 0)
                        .Distinct()
                        .OrderBy(v => v)
                        .ToList();
                }
            });

            Try("pixel types", () =>
            {
                if (caps.ICapPixelType.IsSupported)
                {
                    message.ColorModes = caps.ICapPixelType.GetValues()
                        .Select(ToColorMode)
                        .Where(m => m != null)
                        .Select(m => m!)
                        .Distinct()
                        .ToList();
                }
            });

            Try("feeder", () =>
            {
                message.Feeder = caps.CapFeederEnabled.IsSupported && caps.CapFeederEnabled.CanSet;
                message.Duplex = caps.CapDuplexEnabled.IsSupported && caps.CapDuplexEnabled.CanSet;

                // Sheet-fed only scanners report the feeder as always on.
                if (caps.CapFeederEnabled.IsSupported && !caps.CapFeederEnabled.CanSet && caps.CapFeederEnabled.GetCurrent() == BoolType.True)
                {
                    message.Feeder = true;
                    message.Flatbed = false;
                }
            });

            _out.Write(message);
            return true;
        }

        private bool Scan(TwainSession session, DataSource source, TwainRequest request, CancellationToken cancel)
        {
            if (!request.ShowDriverUi)
            {
                Configure(source, request);
            }

            Directory.CreateDirectory(request.OutputFolder);
            var finished = new ManualResetEventSlim(false);
            var index = 0;
            var duplex = request.PaperSource == "FeederDuplex";
            var failed = false;

            EventHandler<TransferReadyEventArgs> onReady = (s, e) =>
            {
                if (cancel.IsCancellationRequested)
                {
                    e.CancelAll = true;
                }
            };

            EventHandler<DataTransferredEventArgs> onData = (s, e) =>
            {
                try
                {
                    if (e.NativeData == IntPtr.Zero)
                    {
                        return;
                    }

                    index++;
                    var path = Path.Combine(request.OutputFolder, "twain_" + Guid.NewGuid().ToString("N").Substring(0, 8) + "_" + index.ToString("D4") + ".bmp");
                    using (var image = e.GetNativeImageStream())
                    using (var file = File.Create(path))
                    {
                        image.CopyTo(file);
                    }

                    var info = e.ImageInfo;
                    _out.Write(new TwainMessage
                    {
                        Type = TwainMessage.Page,
                        Path = path,
                        Index = index,
                        Width = info?.ImageWidth ?? 0,
                        Height = info?.ImageLength ?? 0,
                        Dpi = info != null && info.XResolution > 0 ? (int)Math.Round(info.XResolution) : request.Dpi,
                        BackSide = duplex && index % 2 == 0,
                    });
                }
                catch (Exception ex)
                {
                    _out.Log("Saving page failed: " + ex);
                    failed = true;
                }
            };

            EventHandler<TransferErrorEventArgs> onError = (s, e) =>
            {
                var code = e.SourceStatus?.ConditionCode ?? ConditionCode.Bummer;
                // An empty feeder after at least one page is the normal end of a batch.
                if (code == ConditionCode.NoMedia && index > 0)
                {
                    return;
                }

                failed = true;
                _out.Error(e.Exception != null ? ErrorText.ForException(source.Name, e.Exception) : ErrorText.ForStatus(source.Name, code, "scan"), code.ToString());
            };

            EventHandler onDisabled = (s, e) => finished.Set();

            session.TransferReady += onReady;
            session.DataTransferred += onData;
            session.TransferError += onError;
            session.SourceDisabled += onDisabled;
            try
            {
                var mode = request.ShowDriverUi ? SourceEnableMode.ShowUI : SourceEnableMode.NoUI;
                var rc = source.Enable(mode, false, IntPtr.Zero);
                if (rc != ReturnCode.Success)
                {
                    var status = source.GetStatus().ConditionCode;
                    _out.Error(ErrorText.ForStatus(source.Name, status, "start"), status.ToString());
                    return false;
                }

                // Wait until the source is done (or the user cancels). A driver window can stay open a long time.
                while (!finished.Wait(250))
                {
                    if (cancel.IsCancellationRequested && !session.IsTransferring)
                    {
                        _out.Log("Cancelled while waiting; forcing the source down.");
                        session.ForceStepDown(4);
                        break;
                    }
                }

                return !failed;
            }
            finally
            {
                session.TransferReady -= onReady;
                session.DataTransferred -= onData;
                session.TransferError -= onError;
                session.SourceDisabled -= onDisabled;
            }
        }

        private void Configure(DataSource source, TwainRequest request)
        {
            var caps = source.Capabilities;
            var feeder = request.PaperSource != "Flatbed";
            var duplex = request.PaperSource == "FeederDuplex";

            Try("transfer mode", () => SetIf(caps.ICapXferMech, XferMech.Native));
            Try("units", () => SetIf(caps.ICapUnits, Unit.Inches));
            Try("pixel type", () =>
            {
                var wanted = request.ColorMode == "Color" ? PixelType.RGB : request.ColorMode == "BlackWhite" ? PixelType.BlackWhite : PixelType.Gray;
                SetIf(caps.ICapPixelType, wanted);
            });
            Try("resolution", () =>
            {
                var dpi = Nearest(caps.ICapXResolution.IsSupported ? caps.ICapXResolution.GetValues().Select(v => (float)v) : null, request.Dpi);
                SetIf(caps.ICapXResolution, (TWFix32)dpi);
                SetIf(caps.ICapYResolution, (TWFix32)dpi);
            });
            Try("feeder", () =>
            {
                SetIf(caps.CapFeederEnabled, feeder ? BoolType.True : BoolType.False);
                if (feeder)
                {
                    SetIf(caps.CapAutoFeed, BoolType.True);
                }

                SetIf(caps.CapDuplexEnabled, duplex ? BoolType.True : BoolType.False);
            });
            Try("page count", () => SetIf(caps.CapXferCount, feeder ? -1 : 1));
            Try("page size", () =>
            {
                var size = request.PageSize switch
                {
                    "A4" => SupportedSize.A4,
                    "A5" => SupportedSize.A5,
                    "Letter" => SupportedSize.USLetter,
                    "Legal" => SupportedSize.USLegal,
                    _ => SupportedSize.None,
                };
                if (size != SupportedSize.None && caps.ICapSupportedSizes.IsSupported && caps.ICapSupportedSizes.GetValues().Contains(size))
                {
                    SetIf(caps.ICapSupportedSizes, size);
                }
            });
            if (request.Brightness != 0)
            {
                Try("brightness", () => SetIf(caps.ICapBrightness, (TWFix32)(request.Brightness * 10f)));
            }

            if (request.Contrast != 0)
            {
                Try("contrast", () => SetIf(caps.ICapContrast, (TWFix32)(request.Contrast * 10f)));
            }
        }

        private void SetIf<T>(ICapWrapper<T> cap, T value)
        {
            if (cap.IsSupported && cap.CanSet)
            {
                var rc = cap.SetValue(value);
                if (rc != ReturnCode.Success)
                {
                    _out.Log("Setting " + cap.Capability + " = " + value + " returned " + rc);
                }
            }
        }

        private static float Nearest(IEnumerable<float>? values, int wanted)
        {
            var list = values?.ToList();
            return list == null || list.Count == 0 ? wanted : list.OrderBy(v => Math.Abs(v - wanted)).First();
        }

        private void Try(string what, Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                _out.Log("Could not set/read " + what + ": " + ex.Message);
            }
        }

        private static string? ToColorMode(PixelType type)
        {
            switch (type)
            {
                case PixelType.RGB:
                    return "Color";
                case PixelType.Gray:
                    return "Grayscale";
                case PixelType.BlackWhite:
                    return "BlackWhite";
                default:
                    return null;
            }
        }
    }
}
