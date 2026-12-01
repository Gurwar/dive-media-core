namespace Media.Avc
{
    internal struct PredictionWeight
    {
        internal int LumaDenom, ChromaDenom, LumaWeight, LumaOffset, CbWeight, CbOffset, CrWeight, CrOffset;
        internal static PredictionWeight Read(SliceHeader header, int index, bool enabled, int list=0)
        {
            int luma = enabled ? SyntaxValues.Get(header,"luma_log2_weight_denom") : 0;
            int chroma = enabled ? SyntaxValues.Get(header,"chroma_log2_weight_denom") : 0;
            var result = new PredictionWeight {LumaDenom=luma,ChromaDenom=chroma,LumaWeight=1<<luma,CbWeight=1<<chroma,CrWeight=1<<chroma};
            if (!enabled) return result;
            string name = "pred_weight_l"+list+"["+index+"].";
            if (SyntaxValues.Get(header,name+"luma_weight_flag") != 0)
            {
                result.LumaWeight=SyntaxValues.Get(header,name+"luma_weight"); result.LumaOffset=SyntaxValues.Get(header,name+"luma_offset");
            }
            if (SyntaxValues.Get(header,name+"chroma_weight_flag") != 0)
            {
                result.CbWeight=SyntaxValues.Get(header,name+"chroma_weight[0]"); result.CbOffset=SyntaxValues.Get(header,name+"chroma_offset[0]");
                result.CrWeight=SyntaxValues.Get(header,name+"chroma_weight[1]"); result.CrOffset=SyntaxValues.Get(header,name+"chroma_offset[1]");
            }
            return result;
        }
    }
}
