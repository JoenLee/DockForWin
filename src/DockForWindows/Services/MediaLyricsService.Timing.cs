using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace DockForWindows.Services;

internal static partial class MediaLyricsService
{
    private static readonly Regex YrcHeader=new(@"^\[(\d{1,8}),(\d{1,8})\]",RegexOptions.Compiled|RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(50));
    private static readonly Regex YrcWord=new(@"\((\d{1,8}),(\d{1,8}),\d+\)",RegexOptions.Compiled|RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(50));
    private static readonly Regex EnhancedStamp=new(@"<(\d{1,3}):(\d{2}(?:\.\d{1,3})?)>",RegexOptions.Compiled|RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(50));
    internal static MediaLyrics ParseYrc(string? yrc,string? lrc=null)
    {
        var lines=new List<LyricLine>();
        foreach(string raw in (yrc??"").Split('\n')){
            if(raw.Length>8192||lines.Count>=5000)continue;string row=raw.Trim();var head=YrcHeader.Match(row);if(!head.Success)continue;
            long start=long.Parse(head.Groups[1].Value,CultureInfo.InvariantCulture),duration=long.Parse(head.Groups[2].Value,CultureInfo.InvariantCulture);if(start+duration>86400000||duration==0)continue;
            var marks=YrcWord.Matches(row);if(marks.Count is 0 or >256)continue;var words=new List<LyricWord>(marks.Count);long previous=start,end=start+duration;bool valid=true;
            for(int i=0;i<marks.Count;i++){
                var m=marks[i];long at=long.Parse(m.Groups[1].Value,CultureInfo.InvariantCulture),length=long.Parse(m.Groups[2].Value,CultureInfo.InvariantCulture);int textStart=m.Index+m.Length,textEnd=i+1<marks.Count?marks[i+1].Index:row.Length;
                if(at<previous||length<=0||at+length>86400000){valid=false;break;}
                string text=row[textStart..textEnd];words.Add(new(TimeSpan.FromMilliseconds(at),TimeSpan.FromMilliseconds(at+length),text));previous=at;end=Math.Max(end,at+length);
            }
            if(valid&&words.Any(w=>!string.IsNullOrWhiteSpace(w.Text)))lines.Add(new(TimeSpan.FromMilliseconds(start),string.Concat(words.Select(w=>w.Text))){End=TimeSpan.FromMilliseconds(end),Words=words.ToArray()});
        }
        if(lines.Count==0)return Parse(lrc,null,false);
        var ordered=lines.OrderBy(l=>l.At).ToArray();return new(ordered,string.Join("\n",ordered.Select(l=>l.Text)),false);
    }
    // Enhanced LRC carries actual word starts. Missing final ends use the next line boundary, never equal subdivisions.
    private static LyricLine[] EnhancedLines(List<LyricLine> input)
    {
        var ordered=input.OrderBy(l=>l.At).ToArray();
        for(int i=0;i<ordered.Length;i++){
            var line=ordered[i];var marks=EnhancedStamp.Matches(line.Text);if(marks.Count is 0 or >256)continue;var words=new List<LyricWord>();bool valid=true;foreach(Match mark in marks)if(double.Parse(mark.Groups[2].Value,CultureInfo.InvariantCulture)>=60)valid=false;
            double StampAt(Match m)=>int.Parse(m.Groups[1].Value,CultureInfo.InvariantCulture)*60+double.Parse(m.Groups[2].Value,CultureInfo.InvariantCulture);
            for(int j=0;valid&&j<marks.Count;j++){
                var m=marks[j];int begin=m.Index+m.Length,end=j+1<marks.Count?marks[j+1].Index:line.Text.Length;string text=line.Text[begin..end];if(string.IsNullOrEmpty(text))continue;
                double at=StampAt(m),until=j+1<marks.Count?StampAt(marks[j+1]):i+1<ordered.Length?ordered[i+1].At.TotalSeconds:at;
                if(at<line.At.TotalSeconds||until<=at||until>86400||double.Parse(m.Groups[2].Value,CultureInfo.InvariantCulture)>=60){valid=false;break;}
                words.Add(new(TimeSpan.FromSeconds(at),TimeSpan.FromSeconds(until),text));
            }
            ordered[i]=line with{Text=EnhancedStamp.Replace(line.Text,""),Words=valid?words.ToArray():Array.Empty<LyricWord>(),End=valid&&words.Count>0?words[^1].End:null};
        }
        return ordered;
    }
}
