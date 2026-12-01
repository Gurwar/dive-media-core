using System;
using System.IO;

namespace Media.Avc
{
    public static class PictureParameterSetParser
    {
        public static PictureParameterSet Parse(byte[] nal, SequenceParameterSet sps)
        {
            if (sps == null) throw new ArgumentNullException(nameof(sps));
            var r = new H264SyntaxReader(nal, 8);
            var p = new PictureParameterSet { Id = r.UE("pic_parameter_set_id", 255), SequenceParameterSetId = r.UE("seq_parameter_set_id", 31) };
            if (p.SequenceParameterSetId != sps.Id) throw new InvalidDataException("PPS references a different SPS.");
            p.EntropyCodingModeFlag = r.Flag("entropy_coding_mode_flag");
            p.BottomFieldPicOrderInFramePresentFlag = r.Flag("bottom_field_pic_order_in_frame_present_flag");
            if (r.UE("num_slice_groups_minus1", 7) != 0) throw new NotSupportedException("FMO / multiple slice groups are not supported by this header parser.");
            p.NumRefIdxL0DefaultActive = r.UE("num_ref_idx_l0_default_active_minus1", 31) + 1;
            p.NumRefIdxL1DefaultActive = r.UE("num_ref_idx_l1_default_active_minus1", 31) + 1;
            p.WeightedPredFlag = r.Flag("weighted_pred_flag"); p.WeightedBipredIdc = r.U("weighted_bipred_idc", 2, 2);
            p.PicInitQp = r.SE("pic_init_qp_minus26", -26 - 6 * ((int)sps.BitDepthLuma - 8), 25) + 26;
            p.PicInitQs = r.SE("pic_init_qs_minus26", -26, 25) + 26;
            p.ChromaQpIndexOffset = r.SE("chroma_qp_index_offset", -12, 12);
            p.DeblockingFilterControlPresentFlag = r.Flag("deblocking_filter_control_present_flag");
            p.ConstrainedIntraPredFlag = r.Flag("constrained_intra_pred_flag");
            p.RedundantPicCntPresentFlag = r.Flag("redundant_pic_cnt_present_flag");
            p.SecondChromaQpIndexOffset = p.ChromaQpIndexOffset;
            if (r.Bits.MoreRbspData())
            {
                p.Transform8x8ModeFlag = r.Flag("transform_8x8_mode_flag");
                if (r.Flag("pic_scaling_matrix_present_flag"))
                {
                    int count = 6 + (p.Transform8x8ModeFlag ? sps.ChromaFormatIdc == 3 ? 6 : 2 : 0);
                    for (int i = 0; i < count; i++)
                        if (r.Flag("pic_scaling_list_present_flag[" + i + "]")) r.ScalingList("scaling_list[" + i + "]", i < 6 ? 16 : 64);
                }
                p.SecondChromaQpIndexOffset = r.SE("second_chroma_qp_index_offset", -12, 12);
            }
            r.Finish(p, true); return p;
        }
    }
}
