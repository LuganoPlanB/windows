// SPDX-FileCopyrightText: Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later

using Microsoft.Windows.AI;
using Microsoft.Windows.AI.Speech;
using System;
using System.Text;
using System.Threading.Tasks;
using Windows.Media.Devices;

Console.OutputEncoding = new UTF8Encoding(false);
try
{
    var factory = SpeechRecognitionModelFactory.Default;
    var state = factory.GetReadyState();
    if (args is ["--install-model"])
    {
        if (state == AIFeatureReadyState.NotReady)
            await factory.EnsureReadyAsync();
        Console.WriteLine(factory.GetReadyState());
        return factory.GetReadyState() == AIFeatureReadyState.Ready ? 0 : 1;
    }
    if (state != AIFeatureReadyState.Ready || args is not ["--listen"])
    {
        Console.WriteLine(state);
        return 0;
    }

    // EOF also ends capture if the desktop process exits unexpectedly.
    var stopped = Task.Run(() => Console.ReadLine());
    using var model = await factory.CreateAsync();
    if (stopped.IsCompleted) return 0;
    var device = MediaDevice.GetDefaultAudioCaptureId(AudioDeviceRole.Default);
    using var recognition = new StreamingRecognition(AudioConfiguration.FromAudioDevice(device), model);
    recognition.Recognized += (_, phrase) =>
    {
        if (!stopped.IsCompleted && !string.IsNullOrWhiteSpace(phrase.Text))
            Console.WriteLine("Text " + phrase.Text.ReplaceLineEndings(" "));
    };
    await recognition.StartContinuousRecognitionAsync();
    Console.WriteLine("Listening");
    await stopped;
    await recognition.StopContinuousRecognitionAsync();
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}
