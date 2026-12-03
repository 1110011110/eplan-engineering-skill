using System;
using System.Collections.Generic;
using System.Linq;

namespace EplanEngineering.Runtime
{
    // These two types carry no wiring logic. The harness compiles the actual config types and guards.
    public struct PointD { public double X, Y; }
    public static class EplanApiToolkit { public sealed class CableCoreMap { } }

    public static partial class EplanSchematicDsl
    {
        // PRODUCTION_MEMBERS

        static void Reject(Action action, string reason)
        {
            try { action(); }
            catch (ArgumentException) { return; }
            throw new Exception("Accepted invalid configuration: " + reason);
        }

        static MotorStarterColumnConfig Motor()
        {
            return new MotorStarterColumnConfig {
                BreakerTag = "-QF1", ContactorTag = "-KM1", StripTag = "-X1", CableTag = "-W1", MotorTag = "-M1",
                PinEvidence = "fixture pin map", ProtectionDescription = "motor protection", MotorDescription = "pump",
                CableType = "4-core", Incoming = new[] { "L1", "L2", "L3", "PE" },
                BreakerPins = new[] { "1", "2", "3", "4", "5", "6" },
                MainContactPins = new[] { "1L1", "2T1", "3L2", "4T2", "5L3", "6T3" },
                CoilCommand = "START", CoilReturn = "0V", Terminals = new[] { "1", "2", "3", "4" },
                Cores = new[] { "1", "2", "3", "4" }
            };
        }

        static SafetyDualChannelConfig Safety()
        {
            return new SafetyDualChannelConfig {
                RelayTag = "-KSR1", InputDeviceTag = "-S1", PinEvidence = "fixture pin map",
                RelaySupplyPins = new[] { "A1", "A2" }, SupplyNets = new[] { "24V", "0V" },
                Channels = new[] {
                    new SafetyChannelConfig { RelayTestPin = "S11", RelayInputPin = "S12", SourcePin = "11",
                        ReturnPin = "12", SafetyOutputContactPins = new[] { "13", "14" }, OutputFeed = "24V", StoNet = "STO01" },
                    new SafetyChannelConfig { RelayTestPin = "S21", RelayInputPin = "S22", SourcePin = "21",
                        ReturnPin = "22", SafetyOutputContactPins = new[] { "23", "24" }, OutputFeed = "24V", StoNet = "STO02" }
                },
                FeedbackLoopPins = new[] { "FB1", "FB2" },
                FeedbackContacts = new[] { new SafetyLoopContact { DeviceTag = "-KM1", Pins = new[] { "21", "22" } } },
                MonitorContactPins = new[] { "21", "22" }, MonitorNormallyClosed = true,
                MonitorFeed = "24V", MonitorNet = "RUN-FEEDBACK"
            };
        }

        public static void Main()
        {
            CheckMotorStarter(Motor()); // Numeric fourth terminal and physical core are both legitimate.
            CheckSafetyDualChannel(Safety()); // The same pin numbers on an external monitored device are independent.
            CheckRelayNetworks(true, "DO", "24V", "24V", "0V");
            CheckRelayNetworks(false, "DO", "0V", "24V", "0V");
            Reject(() => CheckRelayNetworks(true, "DO", "0V", "24V", "0V"), "low-side coil common tied to valve return");
            Reject(() => CheckRelayNetworks(false, "DO", "24V", "24V", "0V"), "high-side coil common tied to valve feed");

            var motor = Motor();
            motor.MotorPins = new[] { "PE", "V", "W", "U" };
            Reject(() => CheckMotorStarter(motor), "phase and motor PE swapped");
            motor = Motor();
            motor.Cores[0] = "GN/YE";
            Reject(() => CheckMotorStarter(motor), "green/yellow core assigned to L1");
            motor = Motor();
            motor.Terminals[0] = "PE";
            Reject(() => CheckMotorStarter(motor), "PE terminal in the switched phase");

            var safety = Safety();
            safety.FeedbackContacts[0].DeviceTag = safety.RelayTag;
            safety.FeedbackContacts[0].Pins = safety.Channels[0].SafetyOutputContactPins;
            Reject(() => CheckSafetyDualChannel(safety), "safety output pins reused as EDM feedback");
            safety = Safety();
            safety.Channels[1].StoNet = "sto01";
            Reject(() => CheckSafetyDualChannel(safety), "STO channels share one outgoing net");
        }
    }
}
