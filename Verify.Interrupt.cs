using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace StarTrail;

public partial class CompanionPanel
{
    sealed class FixtureInput:IWaveIn
    {
        public WaveFormat WaveFormat {get;set;}=new(16000,16,1);
        public event EventHandler<WaveInEventArgs>? DataAvailable;
        public event EventHandler<StoppedEventArgs>? RecordingStopped;
        public bool Open;
        public void StartRecording()=>Open=true;
        public void StopRecording(){Open=false;RecordingStopped?.Invoke(this,new StoppedEventArgs());}
        public void Dispose()=>Open=false;
        public void Push(byte[] block)
        {
            if(!Open)throw new InvalidOperationException("microphone closed during interrupt");
            DataAvailable?.Invoke(this,new WaveInEventArgs(block,block.Length));
        }
    }

    internal async Task VerifyInterrupt(Action<bool,string> check,byte[] phrase,Action end)
    {
        if(!host.Verification)throw new InvalidOperationException();
        FixtureInput mic=null!;
        int opens=0;
        // Each device open has its own callbacks, as with WaveInEvent.
        ear.TestInput=()=>{opens++;return mic=new FixtureInput();};
        async Task Armed(){
            for(int i=0;i<200&&!Monitoring;i++)await Task.Delay(5);
            check(mic.Open&&Monitoring&&rack.Busy,"mic armed only on actual playback");
        }
        check(host.AllowInterrupt(true)&&!host.AllowInterrupt(false),"voice-only default excludes unsolicited playback");
        var reply=Submit("你记得什么",3);
        await Armed();
        var chunk=new byte[1600];
        for(int i=0;i<180;i++)mic.Push(chunk);
        await Dispatcher.Yield(DispatcherPriority.Background);
        check(Monitoring&&rack.Busy,"nine seconds of playback do not consume idle timeout");

        var frames=SpeechBlocks(phrase);
        VerifyAcoustics(check,frames);
        // An isolated syllable must not cancel playback, even when VAD finalizes it later.
        var quiet=new byte[1600];
        foreach(var block in frames.Skip(3).Take(5))mic.Push(block);
        for(int i=0;i<30;i++)mic.Push(quiet);
        await Dispatcher.Yield(DispatcherPriority.Background);
        check(Monitoring&&rack.Busy,"ignore a 250 ms voice burst and its delayed endpoint");
        var noise=new Random(523);
        foreach(var block in frames)mic.Push(WithNoise(block,noise,divisor:100));
        for(int i=0;i<30;i++)mic.Push(quiet);
        await Dispatcher.Yield(DispatcherPriority.Background);
        check(Monitoring&&rack.Busy,"ignore an entire faint utterance during playback");
        // Queue the app's audio 100 ms ahead and return it at low volume through a noisy mic.
        using var source=new RawSourceWaveStream(new MemoryStream(frames.SelectMany(x=>x).ToArray()),mic.WaveFormat);
        var tap=monitor!.Watch(source.ToSampleProvider());
        var output=new float[800];
        for(int i=0;i<frames.Count+2;i++){
            if(i<frames.Count)tap.Read(output,0,output.Length);
            if(i>=2)mic.Push(WithNoise(frames[i-2],noise));
            await Dispatcher.Yield(DispatcherPriority.Background);
        }
        check(Monitoring&&rack.Busy,"delayed attenuated playback echo does not interrupt");
        // Simulate double talk: a different section of the output overlaps the speaker.
        var overlap=frames.Skip(frames.Count/3).Concat(frames).ToList();
        using var other=new RawSourceWaveStream(new MemoryStream(overlap.SelectMany(x=>x).ToArray()),mic.WaveFormat);
        var tail=monitor.Watch(other.ToSampleProvider());
        for(int i=0;i<14;i++){tail.Read(output,0,output.Length);mic.Push(WithNoise(overlap[i],noise));}
        await Dispatcher.Yield(DispatcherPriority.Background);
        check(Monitoring,"continued far-end speech alone never takes over");
        int blocks=0;
        foreach(var frame in frames){
            tail.Read(output,0,output.Length);
            mic.Push(WithNoise(overlap[14+blocks],noise,frame));blocks++;
            await Dispatcher.Yield(DispatcherPriority.Background);
            if(!Monitoring)break;
        }
        check(!Monitoring&&!rack.Busy&&mic.Open&&ear.Capturing&&opens==1&&blocks<frames.Count&&blocks<=20,
            $"voice interrupts playback without losing input or reopening device (fixture {blocks*50} ms from WAV start)");
        await reply.WaitAsync(TimeSpan.FromSeconds(2));
        check(mic.Open&&ear.Capturing&&opens==1,"old playback completion does not restart or stop the live turn");
        Stop();
        check(!mic.Open&&!Engaged,"manual stop releases the promoted microphone");
        host.SetInterruptMode(2);
        check(!host.AllowInterrupt(false)&&host.AllowInterrupt(true),"residency alone cannot start a mic for typed replies or narration");
        var keyboard=Submit("你记得什么",2);
        await Armed();
        await VerifyKeyboard(check,mic,frames);
        Stop();await keyboard;
        check(!mic.Open&&!Engaged&&!rack.Busy,"all-speech interruption opt-in and cancellation");
        var lost=Submit("你记得什么",2);
        await Armed();
        mic.StopRecording();
        await Dispatcher.Yield(DispatcherPriority.Background);
        await lost.WaitAsync(TimeSpan.FromSeconds(2));
        check(!mic.Open&&!Engaged&&!rack.Busy&&opens==3,"device loss while monitoring ends the turn without reopening the default mic");
        host.SetInterruptMode(0);
        check(!host.AllowInterrupt(true)&&!host.AllowInterrupt(false),"disable interruptions");
        host.SetInterruptMode(1);
        var follow=Submit("你记得什么",2);
        await Armed();end();await follow;
        check(!Monitoring&&ear.Capturing&&opens==4,"normal playback hands off to continuous mode without a mic gap");
        Stop();
        var last=Submit("你记得什么",1);
        await last;
        check(!mic.Open&&!Engaged&&!rack.Busy&&opens==4,"last reply never arms another voice turn");
        host.SetInterruptMode(2);
        await SpeakRoute("测试路线");
        check(!mic.Open&&!Engaged&&opens==4,"background narration does not open the mic");
        host.SetInterruptMode(1);
    }
    static List<byte[]> SpeechBlocks(byte[] phrase)
    {
        using var wav=new WaveFileReader(new MemoryStream(phrase));
        var resample=new WdlResamplingSampleProvider(wav.ToSampleProvider(),16000);
        var pcm=new SampleToWaveProvider16(resample);
        var frames=new List<byte[]>();
        var chunk=new byte[1600];
        while(pcm.Read(chunk,0,chunk.Length)==chunk.Length)frames.Add((byte[])chunk.Clone());
        return frames;
    }
    internal static async Task VerifyThinkingPause(LocalEar listener,Timbre speaker)
    {
        // Use the actual async capture and local ASR path; no physical mic or chat requests.
        var mic=new FixtureInput();
        var quiet=new byte[1600];
        var first=SpeechBlocks(await VoiceRack.WindowsAudio(speaker,"我想问一下",default));
        var second=SpeechBlocks(await VoiceRack.WindowsAudio(speaker,"我现在多少级了",default));
        static bool Audible(byte[] block){
            foreach(int x in MemoryMarshal.Cast<byte,short>(block))
                if(Math.Abs(x)>350)return true;
            return false;
        }
        var done=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        int callbacks=0;
        listener.TestInput=()=>mic;
        try{
            listener.Listen((text,error)=>{callbacks++;done.TrySetResult(error??text??"");});
            foreach(var block in first.Take(first.FindLastIndex(Audible)+1))mic.Push(block);
            for(int i=0;i<54&&mic.Open;i++){
                mic.Push(quiet);
                await Task.Delay(50);
            }
            if(!mic.Open||callbacks!=0)throw new InvalidOperationException("thinking pause sent only the first clause");
            foreach(var block in second.SkipWhile(x=>!Audible(x)))mic.Push(block);
            for(int i=0;i<90&&mic.Open;i++){
                mic.Push(quiet);
                await Task.Delay(50);
            }
            string result=await done.Task.WaitAsync(TimeSpan.FromSeconds(8));
            File.AppendAllText("obj/input-test.log",$"thinking pause (2700 ms), {callbacks} turn: {result}\n");
            if(callbacks!=1||!result.Contains("问")||!result.Contains("多少级")||listener.Listening)
                throw new InvalidOperationException("expected one complete two-clause Mandarin turn: "+result);
            // Cancel a provisional transcript. Immediately start another turn
            // and finish it manually while the second decode is in flight.
            async Task SpeakToPause(List<byte[]> blocks){
                foreach(var block in blocks.Take(blocks.FindLastIndex(Audible)+1))mic.Push(block);
                for(int i=0;i<27;i++)mic.Push(quiet);
                await Dispatcher.Yield(DispatcherPriority.Background);
            }
            listener.TestInput=()=>mic=new FixtureInput();
            listener.Listen((_,_)=>callbacks++);
            await SpeakToPause(first);
            listener.Stop();
            var manual=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            listener.Listen((text,error)=>{callbacks++;manual.TrySetResult(error??text??"");});
            await SpeakToPause(second);
            listener.Finish();
            string final=await manual.Task.WaitAsync(TimeSpan.FromSeconds(8));
            if(callbacks!=2||listener.Listening||final.Contains("问一下")||!final.Contains("多少级"))
                throw new InvalidOperationException("stale draft or duplicate submit during manual finish");
            File.AppendAllText("obj/input-test.log","cancelled draft discarded; manual finish submitted once\n");
        }finally{listener.Stop();listener.TestInput=null;}
    }
    static void VerifyAcoustics(Action<bool,string> check,List<byte[]> frames)
    {
        // Render through a simulated speaker with a coloured response, early
        // reflections, soft clipping and non-frame-aligned device latency.
        var raw=frames.SelectMany(x=>x).ToArray();
        var audio=MemoryMarshal.Cast<byte,short>(raw);
        foreach(int delay in new[]{167,733}){
            using var source=new RawSourceWaveStream(new MemoryStream(raw),new WaveFormat(16000,16,1));
            var reference=new PlaybackReference();
            var tap=reference.Watch(source.ToSampleProvider());
            using var mic=new MicBuffer(playback:reference);
            var render=new float[800];
            var block=new byte[1600];
            var input=MemoryMarshal.Cast<byte,short>(block);
            int active=0,filtered=0;
            for(int frame=0;frame<frames.Count+20&&!mic.Started;frame++){
                if(frame==frames.Count)mic.EndPlayback();
                tap.Read(render,0,render.Length);
                for(int i=0;i<input.Length;i++){
                    int j=frame*800+i-delay*16;
                    if(j<1400||j>=audio.Length){input[i]=0;continue;}
                    double value=audio[j]-.87*audio[j-4]+.9*audio[j-81]-.84*audio[j-263]+.75*audio[j-593]
                        -.72*audio[j-702]+.66*audio[j-870]+.61*audio[j-1039]-.58*audio[j-1325];
                    input[i]=(short)(5500*Math.Tanh(value/12000));
                }
                mic.Push(block);
                double energy=0;
                foreach(int v in input)energy+=(double)v*v;
                if(energy>400d*400*input.Length){active++;if(mic.Level==0)filtered++;}
            }
            check(mic.SpeechGate&&!mic.Started&&active>=20&&filtered>=active*.60,
                $"room echo at {delay} ms does not interrupt (filtered {filtered}/{active}, triggered={mic.Started})");
        }
        using var turn=new MicBuffer();
        var quiet=new byte[1600];
        foreach(var block in frames.Skip(3).Take(13))turn.Push(block);
        for(int i=0;i<40&&!turn.Finished;i++)turn.Push(quiet);
        check(turn.Started&&!turn.Finished,"two second thinking pause keeps the first clause open");
        turn.SetDraft("我想问一下……");
        for(int i=0;i<15;i++)turn.Push(quiet);
        check(turn.Paused&&!turn.Finished,"unfinished local draft extends the thinking pause");
        foreach(var block in frames.Skip(3).Take(13))turn.Push(block);
        check(turn.Started&&!turn.Paused,"continuation discards provisional end of turn");
        for(int i=0;i<45&&!turn.Finished;i++){
            turn.Push(quiet);
            if(turn.Paused)turn.SetDraft("能听到我说话吗？");
        }
        check(turn.Finished,"a completed question does not wait for the full thinking timeout");
        check(TurnTiming.WaitMs(PauseMode.Quick,"然后")==1100&&TurnTiming.WaitMs(PauseMode.Patient,"好了？")==4000,
            "fixed pause timing overrides draft hints");
        using var boundary=new MicBuffer(pace:PauseMode.Patient);
        foreach(var block in frames.Skip(3).Take(13))boundary.Push(block);
        for(int i=0;i<40&&!boundary.Paused;i++)boundary.Push(quiet);
        check(boundary.Paused,"first clause reached a tentative endpoint");
        for(int i=0;i<57;i++)boundary.Push(quiet);
        foreach(var block in frames.Skip(3).Take(12)){
            boundary.Push(block);
            if(boundary.Finished)break;
        }
        check(!boundary.Paused&&!boundary.Finished,"onset one frame before the deadline preserves the second clause");
    }
    async Task VerifyKeyboard(Action<bool,string> check,FixtureInput mic,List<byte[]> frames)
    {
        // A brief speech leak should not let a single keystroke complete an interruption.
        var keys=new Random(38);
        var quiet=new byte[1600];
        foreach(var block in frames.Skip(6).Take(5))mic.Push(block);
        await Dispatcher.Yield(DispatcherPriority.Background);
        check(Monitoring&&rack.Busy,"brief leak before a keystroke");
        mic.Push(KeyTap(quiet,keys));
        await Dispatcher.Yield(DispatcherPriority.Background);
        check(Monitoring&&rack.Busy,"keyboard tap following a brief speech leak does not interrupt");
        for(int i=0;i<60;i++)mic.Push(i%2==0?KeyTap(quiet,keys):quiet);
        for(int i=0;i<30;i++)mic.Push(quiet);
        await Dispatcher.Yield(DispatcherPriority.Background);
        check(Monitoring&&rack.Busy,"rapid typing does not interrupt playback");
        using(var typing=new MicBuffer(playback:new PlaybackReference())){
            int sent=0;
            foreach(var block in frames){
                typing.Push(sent++%3==0?KeyTap(block,keys):block);
                if(typing.Started)break;
            }
            check(typing.Started&&sent<=20,$"speech while typing still interrupts ({sent*50} ms from WAV start)");
        }
        using(var ringing=new MicBuffer(playback:new PlaybackReference())){
            foreach(var block in frames.Skip(10).Take(5))ringing.Push(block);
            for(int i=0;i<12;i++)ringing.Push(KeyTap(quiet,keys,160),300);
            check(!ringing.Started,"longer keyboard tails at maximum input gain do not complete a speech leak");
        }
        using var source=new RawSourceWaveStream(new MemoryStream(frames.SelectMany(x=>x).ToArray()),mic.WaveFormat);
        var tap=monitor!.Watch(source.ToSampleProvider());
        var output=new float[800];
        for(int i=0;i<frames.Count+2;i++){
            if(i<frames.Count)tap.Read(output,0,output.Length);
            if(i<2)continue;
            var echo=WithNoise(frames[i-2],keys);
            mic.Push(i%2==0?KeyTap(echo,keys):echo);
            await Dispatcher.Yield(DispatcherPriority.Background);
        }
        check(Monitoring&&rack.Busy,"typing over delayed playback echo does not interrupt");
    }

    static byte[] KeyTap(byte[] input,Random noise,int decay=45)
    {
        var block=(byte[])input.Clone();
        var data=MemoryMarshal.Cast<byte,short>(block);
        int start=noise.Next(0,480);
        for(int i=0;i<320;i++){
            double tap=noise.Next(-20000,20001)*Math.Exp(-(double)i/decay);
            data[start+i]=(short)Math.Clamp(data[start+i]+tap,short.MinValue,short.MaxValue);
        }
        return block;
    }
    static byte[] WithNoise(byte[] input,Random noise,byte[]? speech=null,int divisor=5)
    {
        var block=(byte[])input.Clone();
        var samples=MemoryMarshal.Cast<byte,short>(block);
        var user=MemoryMarshal.Cast<byte,short>(speech.AsSpan());
        for(int i=0;i<samples.Length;i++)
            samples[i]=(short)Math.Clamp(samples[i]/divisor+noise.Next(-20,21)+(speech==null?0:user[i]),short.MinValue,short.MaxValue);
        return block;
    }
}
