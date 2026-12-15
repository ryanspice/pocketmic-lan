import SwiftUI

struct ReceiverView: View {
    @StateObject private var receiver = PocketMicReceiver()
    @State private var pairingKey = ""
    @State private var port = "49500"

    var body: some View {
        VStack(spacing: 0) {
            HStack(spacing: 12) {
                Image(systemName: "waveform")
                    .font(.title)
                    .foregroundStyle(Color.accentColor)
                    .frame(width: 44, height: 44)
                    .background(Color.accentColor.opacity(0.12), in: RoundedRectangle(cornerRadius: 12))
                    .accessibilityHidden(true)
                VStack(alignment: .leading, spacing: 2) {
                    Text("PocketMic")
                        .font(.title2.weight(.semibold))
                    Text("macOS receiver preview")
                        .font(.subheadline)
                        .foregroundStyle(.secondary)
                }
                Spacer()
                Label(receiver.status, systemImage: receiver.isListening ? "waveform.circle.fill" : "waveform.circle")
                    .font(.headline)
                    .fixedSize(horizontal: false, vertical: true)
            }
            .padding(20)
            Divider()
            ScrollView {
                VStack(alignment: .leading, spacing: 16) {
                    pairing
                    microphone
                    Text("Preview limitation: one receiving audio client is supported at a time. Keep PocketMic open while streaming. The Mac preview accepts PCM v1 only; select PCM on the sender. Opus, discovery, background service, and signed distribution are not included yet.")
                        .font(.footnote)
                        .foregroundStyle(.secondary)
                }
                .padding(20)
            }
            Divider()
            HStack {
                Text("PCM v1 · 48 kHz · mono")
                    .font(.callout)
                    .foregroundStyle(.secondary)
                Spacer()
                Button {
                    if receiver.isListening {
                        receiver.stop()
                    } else {
                        receiver.start(portText: port, pairingKey: pairingKey)
                    }
                } label: {
                    Label(receiver.isListening ? LocalizedStringKey("Stop receiver") : LocalizedStringKey("Start receiver"),
                          systemImage: receiver.isListening ? "stop.fill" : "play.fill")
                }
                .buttonStyle(.borderedProminent)
                .controlSize(.large)
                .keyboardShortcut(.defaultAction)
                .disabled(!receiver.isListening && pairingKey.isEmpty)
            }
            .padding(20)
            .background(.regularMaterial)
        }
    }

    private var pairing: some View {
        GroupBox("Pairing") {
            VStack(alignment: .leading, spacing: 12) {
                Grid(alignment: .leading, horizontalSpacing: 16, verticalSpacing: 10) {
                    GridRow {
                        Text("Audio port")
                            .accessibilityHidden(true)
                        TextField("Audio port", text: $port, prompt: Text(verbatim: ""))
                            .monospacedDigit()
                            .frame(maxWidth: 110)
                    }
                    GridRow {
                        Text("Pairing key")
                            .accessibilityHidden(true)
                        SecureField("Pairing key", text: $pairingKey, prompt: Text(verbatim: ""))
                    }
                }
                .textFieldStyle(.roundedBorder)
                .disabled(receiver.isListening)
                Text("Use the same pairing key in the Android or iOS sender. Enter this Mac’s local network address in the sender.")
                    .font(.callout)
                    .foregroundStyle(.secondary)
            }
            .padding(.top, 6)
        }
    }

    private var microphone: some View {
        GroupBox("Virtual microphone") {
            VStack(alignment: .leading, spacing: 10) {
                HStack {
                    Text("Authenticated packets:")
                    Spacer()
                    Text(receiver.authenticatedPackets, format: .number)
                        .font(.headline.monospacedDigit())
                }
                .accessibilityElement(children: .combine)
                Text("PocketMic Virtual Mic appears in macOS sound input devices after the driver is installed. Choose it in the app that should receive audio.")
                    .font(.callout)
                    .foregroundStyle(.secondary)
                if let warning = receiver.codecWarning {
                    Label(warning, systemImage: "exclamationmark.triangle.fill")
                        .foregroundStyle(.primary)
                        .fixedSize(horizontal: false, vertical: true)
                        .textSelection(.enabled)
                }
                if let error = receiver.errorMessage {
                    Label(error, systemImage: "exclamationmark.circle.fill")
                        .foregroundStyle(.primary)
                        .textSelection(.enabled)
                }
            }
            .frame(maxWidth: .infinity, alignment: .leading)
            .padding(.top, 6)
        }
    }
}
