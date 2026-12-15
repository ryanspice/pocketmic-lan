import SwiftUI

struct ContentView: View {
    @StateObject private var streamer = AudioStreamer()
    @State private var host = ""
    @State private var port = "49500"
    @State private var pairingKey = ""

    var body: some View {
        NavigationStack {
            Form {
                Section("PocketMic receiver") {
                    VStack(alignment: .leading, spacing: 4) {
                        Text("IP address or host name")
                            .font(.caption)
                            .foregroundStyle(.secondary)
                            .accessibilityHidden(true)
                        TextField("IP address or host name", text: $host, prompt: Text(verbatim: ""))
                            .textInputAutocapitalization(.never)
                            .autocorrectionDisabled()
                            .keyboardType(.URL)
                    }
                    VStack(alignment: .leading, spacing: 4) {
                        Text("Audio port")
                            .font(.caption)
                            .foregroundStyle(.secondary)
                            .accessibilityHidden(true)
                        TextField("Audio port", text: $port, prompt: Text(verbatim: ""))
                            .keyboardType(.numberPad)
                    }
                    VStack(alignment: .leading, spacing: 4) {
                        Text("Pairing key")
                            .font(.caption)
                            .foregroundStyle(.secondary)
                            .accessibilityHidden(true)
                        SecureField("Pairing key", text: $pairingKey, prompt: Text(verbatim: ""))
                            .textInputAutocapitalization(.never)
                            .autocorrectionDisabled()
                    }
                }
                .textFieldStyle(.roundedBorder)
                .disabled(streamer.isStreaming || streamer.isStarting)

                Section {
                    Label {
                        Text(streamer.status)
                            .font(.headline)
                    } icon: {
                        if streamer.isStarting {
                            ProgressView()
                                .accessibilityHidden(true)
                        } else {
                            Image(systemName: streamer.isStreaming ? "waveform.circle.fill" : "mic.circle")
                                .foregroundStyle(streamer.isStreaming ? Color.green : Color.secondary)
                                .accessibilityHidden(true)
                        }
                    }
                    Button {
                        if streamer.isStreaming || streamer.isStarting {
                            streamer.stop()
                        } else {
                            streamer.start(host: host, port: port, pairingKey: pairingKey)
                        }
                    } label: {
                        Label(buttonTitle, systemImage: actionSymbol)
                            .fontWeight(.semibold)
                            .multilineTextAlignment(.center)
                            .frame(maxWidth: .infinity)
                    }
                    .buttonStyle(.borderedProminent)
                    .controlSize(.large)
                    .tint(streamer.isStreaming || streamer.isStarting ? .red : .accentColor)
                    .disabled(!streamer.isStreaming && !streamer.isStarting && (host.isEmpty || pairingKey.isEmpty))
                }

                Section("About this iOS preview") {
                    Text("Streams 48 kHz mono PCM audio to a PocketMic receiver on the same private Wi-Fi network. Enter the receiver IP address and pairing key shown in its app.")
                        .font(.footnote)
                        .foregroundStyle(.secondary)
                    Text("Keep PocketMic in the foreground while streaming. QR pairing, receiver discovery, and Opus are not included in this initial iOS client.")
                        .font(.footnote)
                        .foregroundStyle(.secondary)
                }
            }
            .scrollDismissesKeyboard(.interactively)
            .navigationTitle("PocketMic")
            .alert("PocketMic issue", isPresented: Binding(
                get: { streamer.errorMessage != nil },
                set: { if !$0 { streamer.errorMessage = nil } }
            )) {
                Button("OK", role: .cancel) { streamer.errorMessage = nil }
            } message: {
                Text(streamer.errorMessage ?? "")
            }
        }
    }

    private var actionSymbol: String {
        if streamer.isStarting { return "xmark" }
        return streamer.isStreaming ? "stop.fill" : "mic.fill"
    }

    private var buttonTitle: LocalizedStringKey {
        if streamer.isStarting { return "Cancel microphone request" }
        return streamer.isStreaming ? "Stop microphone" : "Start microphone"
    }
}
