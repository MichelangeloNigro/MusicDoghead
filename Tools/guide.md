# MusicDoghead Audio Designer Guide

This guide explains how the `analyze_song.py` tool processes audio files to generate rhythm charts, helping audio designers understand what to expect from different audio characteristics.

## Overview

The MusicDoghead chart generator analyzes audio files to create structured gameplay experiences. Understanding how it interprets your audio will help you optimize songs for better chart generation.

## How the Generator Works

### 1. Audio Feature Detection

The tool analyzes three key audio features:

**Onset Strength**: Detects percussive attacks and transients
- Drums, cymbals, snare hits
- Sharp sound beginnings
- High-frequency content

**RMS Energy**: Measures sustained loudness
- Overall volume levels
- Bass frequencies
- Continuous sound content

**Beat Tracking**: Identifies rhythmic pulses
- Regular musical timing
- Strong rhythmic elements
- Danceable sections

### 2. Candidate Generation Process

The generator creates "musical candidates" from these features:
1. Combines beats and transients to find significant moments
2. Assigns each candidate a musical importance score
3. Creates time-based points that can become obstacles

## What Audio Characteristics Produce Good Results

### Optimal Audio Features

**Strong Rhythmic Elements**
- Clear, consistent beats (4/4, 3/4, etc.)
- Distinct drum patterns
- Regular tempo with minimal variation
- Good separation between instruments

**Dynamic Range**
- Clear contrast between quiet and loud sections
- Distinct percussive hits that stand out
- Well-balanced mix where important elements aren't buried

**Musical Structure**
- Clear verses, choruses, and bridges
- Build-ups and drops
- Distinct musical sections with different energy levels

### Audio Characteristics to Avoid

**Flat or Monotone Audio**
- Low dynamic range
- No clear percussive elements
- Even volume throughout
- Poor separation between instruments

**Over-compressed Audio**
- Very loud, flat sound
- Loss of natural dynamics
- No distinction between quiet and loud moments

**Noisy or Distorted Sections**
- Excessive background noise
- Clipping or distortion
- Unnatural audio artifacts

## Difficulty-Specific Behavior

### Easy Difficulty
- **Spacing**: 0.85 seconds minimum between notes
- **Notes**: 40% of maximum possible
- **Obstacles**: Simple A, B, A_B only
- **Focus**: Playable even with minimal musical content

### Medium Difficulty
- **Spacing**: 0.44 seconds minimum between notes  
- **Notes**: 68% of maximum possible
- **Obstacles**: All simple types + UP/DOWN combinations
- **Focus**: Balanced challenge with some complexity

### Hard Difficulty
- **Spacing**: 0.25 seconds minimum between notes
- **Notes**: 100% of maximum possible
- **Obstacles**: All obstacle types including rotations
- **Focus**: Maximum musical content with complex patterns

## Section Analysis (Camera/Scoring Changes)

The generator divides your song into energy sections:

### Section Types and Energy Levels

**Calm Sections** (Lowest 24% energy)
- Quiet moments, ambient passages
- Minimal percussive elements
- Low RMS energy

**Normal Sections** (Next 38% energy) 
- Regular musical content
- Balanced dynamics
- Standard rhythmic elements

**Chorus Sections** (Next 26% energy)
- Peak musical moments
- Strong rhythmic emphasis
- High energy builds

**Chaotic Sections** (Highest 12% energy)
- Maximum energy peaks
- Complex rhythmic patterns
- Intense percussive hits

## Predicting Chart Output

### What to Expect from Different Audio Types

**Rock/Pop Songs**
- Good beat detection
- Clear drum patterns
- Strong chorus sections
- Likely to produce well-distributed charts

**Electronic/Dance Music**
- Excellent rhythmic content
- Clear tempo and beats
- Distinct build-ups and drops
- High-quality charts with good section transitions

**Ambient/Slow Music**
- Fewer candidates detected
- More calm/normal sections
- May result in sparse charts on easy difficulty
- Could be challenging for hard difficulty

**Complex/Busy Mixes**
- Many candidates detected
- Rich musical content
- Good variety in obstacle types
- Potential for complex hard charts

## Audio Preparation Tips

### For Best Results

1. **Maintain Dynamic Range**
   - Avoid excessive compression
   - Keep quiet and loud sections distinct
   - Preserve natural audio dynamics

2. **Ensure Clear Separation**
   - Separate instruments clearly
   - Make drums and percussive elements stand out
   - Avoid masking between important elements

3. **Create Musical Structure**
   - Have clear verses/choruses
   - Include build-ups and drops
   - Maintain consistent tempo

4. **Optimize for Different Difficulties**
   - Easy: Focus on strong, clear beats
   - Medium: Add some complexity and variety
   - Hard: Maximize rhythmic content and energy

### Testing Your Audio

1. **Run Multiple Difficulty Levels**
   ```bash
   python Tools/analyze_song.py --input your_audio.mp3 --output easy_chart.json --difficulty easy
   python Tools/analyze_song.py --input your_audio.mp3 --output medium_chart.json --difficulty medium  
   python Tools/analyze_song.py --input your_audio.mp3 --output hard_chart.json --difficulty hard
   ```

2. **Check Candidate Count**
   - Easy: Expect 100-300 candidates
   - Medium: Expect 300-500 candidates  
   - Hard: Expect 500+ candidates

3. **Monitor Section Distribution**
   - Look for good variety in section types
   - Ensure clear transitions between sections

## Parameter Tuning Guide

### Key Parameters to Adjust

**Min Spacing**: Controls note density (default varies by difficulty)
- Lower values = denser charts
- Higher values = more readable charts

**Density**: Overall note count multiplier (0.0-1.0)
- Lower values = fewer notes
- Higher values = more notes

**Importance Weight**: How much musical cues affect selection (0.0-1.0)
- Lower values = more random selection
- Higher values = more musically significant moments

### When to Override Defaults

**For Sparse Audio**
- Increase min_spacing to prevent overcrowding
- Increase density to get more notes

**For Dense Audio**  
- Decrease min_spacing to allow more notes
- Decrease density to improve readability

**For Complex Sections**
- Adjust section_window to change analysis granularity
- Modify travel_time_chance for visual variety

## Troubleshooting Common Issues

### Too Few Notes Generated
- **Cause**: Low dynamic range or minimal percussive content
- **Solution**: Add more rhythmic elements or increase density parameter

### Too Many Notes Generated  
- **Cause**: Very dense audio with no clear sections
- **Solution**: Decrease density or increase min_spacing

### Poor Section Transitions
- **Cause**: Flat audio with little energy variation
- **Solution**: Add dynamic contrast to different sections

### Unbalanced Obstacle Types
- **Cause**: Audio lacks variety in rhythmic content
- **Solution**: Ensure different sections have distinct musical characteristics

## Best Practices Summary

1. **Start with clear, rhythmic audio**
2. **Maintain good dynamic range**
3. **Create distinct musical sections**  
4. **Test multiple difficulty levels**
5. **Adjust parameters based on results**
6. **Focus on what makes the music fun to play**

By following these guidelines and understanding how your audio will be interpreted, you can create songs that generate high-quality, engaging charts for MusicDoghead gameplay.