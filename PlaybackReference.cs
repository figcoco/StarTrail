using NAudio.Wave;
using NAudio.Dsp;
using System.Runtime.InteropServices;

namespace StarTrail;

// Tap the app's own post-volume samples, never system/loopback audio. A small mono
// ring covers output buffering, microphone latency and a short speaker-to-mic delay.
sealed class PlaybackReference
{
    const int Rate=16000,Capacity=Rate*3/5;
    readonly float[] ring=new float[Capacity],scratch=new float[Capacity];
    readonly EchoSpectrum spectrum=new();
    int write,total;
    double next;

    sealed class Tap(ISampleProvider source,PlaybackReference reference):ISampleProvider
    {
        public WaveFormat WaveFormat=>source.WaveFormat;
        public int Read(float[] buffer,int offset,int count)
        {
            int n=source.Read(buffer,offset,count);
            reference.Add(buffer.AsSpan(offset,n),WaveFormat.SampleRate,WaveFormat.Channels);
            return n;
        }
    }
    public ISampleProvider Watch(ISampleProvider source)=>new Tap(source,this);
    void Add(ReadOnlySpan<float> data,int rate,int channels)
    {
        int frames=data.Length/channels;
        lock(ring){
            for(;next<frames;next+=(double)rate/Rate){
                int i=(int)next*channels;
                float mono=0;
                for(int c=0;c<channels;c++)mono+=data[i+c];
                ring[write]=mono/channels;
                spectrum.Add(ring[write]);
                write=(write+1)%Capacity;
                if(total<Capacity)total++;
            }
            next-=frames;
        }
    }

    // Reject correlated copies before VAD. Compare 50 ms blocks at a range of delays;
    // normalization makes this independent of the volume and mic gain settings.
    public bool IsEcho(ReadOnlySpan<byte> pcm)
    {
        var mic=MemoryMarshal.Cast<byte,short>(pcm);
        if(mic.Length<320||mic.Length>1600){spectrum.Reset();return false;}
        float power=0;
        for(int i=0;i<mic.Length;i+=5)power+=(float)mic[i]*mic[i];
        if(power<mic.Length*20){spectrum.Reset();return false;}
        int count;
        lock(ring){
            count=total;
            if(count<mic.Length)return false;
            if(spectrum.Matches(mic))return true;
            int start=(write+Capacity-count)%Capacity;
            int first=Math.Min(count,Capacity-start);
            ring.AsSpan(start,first).CopyTo(scratch);
            ring.AsSpan(0,count-first).CopyTo(scratch.AsSpan(first));
        }
        for(int j=count-mic.Length;j>=0;j-=2){
            float dot=0,energy=0;
            for(int i=0;i<mic.Length;i+=5){
                float sample=scratch[j+i];
                dot+=sample*mic[i];energy+=sample*sample;
            }
            if(energy>1e-6f&&dot*dot>.36f*power*energy)return true;
        }
        return false;
    }
}

// Reflections change waveform phase. Compare the sequence of short spectra too:
// a shared time offset over multiple frames is stronger evidence than a single
// similar vowel. Only the app's own rendered signal is used as a reference.
sealed class EchoSpectrum
{
    const int Hop=200,Width=Hop*2,Size=512,Bins=108,History=104;
    readonly float[] window=new float[Width],render=new float[History*Bins],capture=new float[6*Bins];
    readonly Complex[] fft=new Complex[Size];
    static readonly float[] hann=Enumerable.Range(0,Width)
        .Select(i=>(float)FastFourierTransform.HannWindow(i,Width)).ToArray();
    int samples,slices,expected=-1,misses;
    public void Reset(){Array.Clear(capture);expected=-1;misses=0;}

    public void Add(float sample)
    {
        window[samples++]=sample;
        if(samples<Width)return;
        Transform(window,render.AsSpan(slices++%History*Bins,Bins));
        Array.Copy(window,Hop,window,0,Hop);
        samples=Hop;
    }
    void Transform(ReadOnlySpan<float> input,Span<float> output)
    {
        for(int i=0;i<Width;i++)fft[i]=new Complex{X=input[i]*hann[i]};
        Array.Clear(fft,Width,Size-Width);
        FastFourierTransform.FFT(true,9,fft);
        float energy=0;
        for(int i=0;i<Bins;i++){
            var bin=fft[i+3]; // 94 Hz to about 3.4 kHz
            float p=bin.X*bin.X+bin.Y*bin.Y;
            output[i]=MathF.Sqrt(p);energy+=p;
        }
        if(energy<1e-9f){output.Clear();return;}
        float scale=1/MathF.Sqrt(energy);
        for(int i=0;i<Bins;i++)output[i]*=scale;
    }
    float Similarity(int end,int back)
    {
        float dot=0;
        for(int part=0;part<2;part++){
            int a=(back*2+part)*Bins,b=(end-4*back-2*part)%History*Bins;
            for(int i=0;i<Bins;i++)dot+=capture[a+i]*render[b+i];
        }
        return dot*.5f;
    }
    public bool Matches(ReadOnlySpan<short> mic)
    {
        if(mic.Length!=Width*2){Reset();return false;}
        if(expected>=0)expected+=4;
        Array.Copy(capture,0,capture,2*Bins,4*Bins);
        Span<float> block=stackalloc float[Width];
        for(int part=0;part<2;part++){
            for(int i=0;i<Width;i++)block[i]=mic[(1-part)*Width+i]/32768f;
            Transform(block,capture.AsSpan(part*Bins,Bins));
        }
        int best=-1;
        float score=0;
        for(int end=slices-1;end>=Math.Max(0,slices-History)+10;end--){
            // Once synchronized, the next matching reference should be 50 ms
            // later, even if playback is buffered in bursts or has just stopped.
            if(expected>=0&&Math.Abs(end-expected)>4)continue;
            float current=Similarity(end,0);
            if(current<.6f)continue;
            float previous=Similarity(end,1);
            if(previous<.58f)continue;
            float confidence=current+previous+Similarity(end,2);
            if(confidence>score){score=confidence;best=end;}
        }
        if(score>=(expected>=0?1.98f:2.22f)){expected=best;misses=0;return true;}
        if(++misses>=6)expected=-1;
        return false;
    }
}
