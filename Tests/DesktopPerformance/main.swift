import Foundation

// Offline workload: microphone-size frames plus caption packets, with no devices or requests.
var segmenter = SpeechSegmenter(silence: 0.6)
var utterances = 0
let audioSeconds = 180
let frameSamples = 2400
let started = Date()
for packet in 0..<(audioSeconds * 10) {
    let voiced = packet > 9 && packet % 30 < 20
    let samples: [Int16] = (0..<frameSamples).map { index in
        guard voiced else { return 0 }
        return Int16(5000 * sin(Double(packet * frameSamples + index) * 2 * .pi * 180 / Double(PCM.rate)))
    }
    utterances += segmenter.push(samples).count
}
if segmenter.flush() != nil { utterances += 1 }
let elapsed = Date().timeIntervalSince(started)
let parseStarted = Date()
var parsed = 0
for index in 0..<10_000 {
    if LiveEvent.parse("{\"type\":\"session.input_transcript.delta\",\"delta\":\"báo giá \(index)\"}") != nil { parsed += 1 }
    if !SonioxEvent.parse("{\"tokens\":[{\"text\":\"报价\",\"is_final\":true,\"translation_status\":\"original\",\"language\":\"zh\",\"speaker\":\"1\"}]}").isEmpty { parsed += 1 }
}
let parseElapsed = Date().timeIntervalSince(parseStarted)
print(String(format: "OFFLINE_BENCH audio=%ds processed=%.3fs rate=%.1fx utterances=%d", audioSeconds, elapsed, Double(audioSeconds) / max(elapsed, 0.000001), utterances))
print(String(format: "OFFLINE_BENCH captionPackets=%d processed=%.3fs", parsed, parseElapsed))
guard utterances > 0 && parsed == 20_000 else { exit(1) }
