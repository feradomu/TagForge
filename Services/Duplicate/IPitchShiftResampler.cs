namespace CueForge.Services.Duplicate;
public interface IPitchShiftResampler
{
    AudioSegment ApplyPitchShift(AudioSegment original, float shiftPercent);
}

