using System;
using System.IO;

namespace Media.Avc
{
    public static class SliceHeaderParser
    {
        public static SliceHeader Parse(byte[] nal, PictureParameterSet pps, SequenceParameterSet sps)
        {
            if (pps == null || sps == null) throw new ArgumentNullException(pps == null ? nameof(pps) : nameof(sps));
            if (nal == null || nal.Length == 0) throw new InvalidDataException("Missing slice NAL.");
            int type = nal[0] & 31;
            if (type != 1 && type != 5) throw new NotSupportedException("Slice parsing supports ordinary and IDR slices (NAL types 1 and 5).");
            var r = new H264SyntaxReader(nal, type);
            var h = new SliceHeader { IsIdr = type == 5 };
            h.FirstMbInSlice = r.UE("first_mb_in_slice", 1048575); h.SliceType = r.UE("slice_type", 9);
            h.PictureParameterSetId = r.UE("pic_parameter_set_id", 255); h.SequenceParameterSetId = sps.Id;
            if (h.PictureParameterSetId != pps.Id || pps.SequenceParameterSetId != sps.Id) throw new InvalidDataException("Slice parameter-set references do not match.");
            uint sliceType = h.SliceType % 5;
            bool intra = sliceType == 2 || sliceType == 4;
            if (h.IsIdr && !intra) throw new InvalidDataException("IDR slice must be I or SI.");
            if (sps.SeparateColourPlaneFlag) r.U("colour_plane_id", 2, 2);
            h.FrameNum = r.U("frame_num", sps.Log2MaxFrameNum);
            if (h.IsIdr && h.FrameNum != 0) throw new InvalidDataException("IDR frame_num must be zero.");
            if (!sps.FrameMbsOnlyFlag)
            {
                h.FieldPicFlag = r.Flag("field_pic_flag");
                if (h.FieldPicFlag) h.BottomFieldFlag = r.Flag("bottom_field_flag");
            }
            uint frameFactor = sps.FrameMbsOnlyFlag || h.FieldPicFlag ? 1u : 2u;
            uint mbaffFactor = sps.MbAdaptiveFrameFieldFlag && !h.FieldPicFlag ? 2u : 1u;
            if ((long)h.FirstMbInSlice * mbaffFactor >= (long)sps.PicWidthInMbs * sps.PicHeightInMapUnits * frameFactor)
                throw new InvalidDataException("first_mb_in_slice is outside the picture.");
            if (h.IsIdr) h.IdrPicId = r.UE("idr_pic_id", 65535);
            if (sps.PicOrderCntType == 0)
            {
                h.PicOrderCntLsb = r.U("pic_order_cnt_lsb", sps.Log2MaxPicOrderCntLsb);
                if (pps.BottomFieldPicOrderInFramePresentFlag && !h.FieldPicFlag) h.DeltaPicOrderCntBottom = r.SE("delta_pic_order_cnt_bottom");
            }
            else if (sps.PicOrderCntType == 1 && !sps.DeltaPicOrderAlwaysZeroFlag)
            {
                h.DeltaPicOrderCnt0 = r.SE("delta_pic_order_cnt[0]");
                if (pps.BottomFieldPicOrderInFramePresentFlag && !h.FieldPicFlag) h.DeltaPicOrderCnt1 = r.SE("delta_pic_order_cnt[1]");
            }
            if (pps.RedundantPicCntPresentFlag) r.UE("redundant_pic_cnt", 127);
            if (sliceType == 1) r.Flag("direct_spatial_mv_pred_flag");
            if (!intra)
            {
                h.NumRefIdxL0Active = pps.NumRefIdxL0DefaultActive;
                h.NumRefIdxL1Active = sliceType == 1 ? pps.NumRefIdxL1DefaultActive : 0;
                if (r.Flag("num_ref_idx_active_override_flag"))
                {
                    h.NumRefIdxL0Active = r.UE("num_ref_idx_l0_active_minus1", 31) + 1;
                    if (sliceType == 1) h.NumRefIdxL1Active = r.UE("num_ref_idx_l1_active_minus1", 31) + 1;
                }
                ListModifications(r, "l0");
                if (sliceType == 1) ListModifications(r, "l1");
            }
            if ((pps.WeightedPredFlag && (sliceType == 0 || sliceType == 3)) || (pps.WeightedBipredIdc == 1 && sliceType == 1))
                Weights(r, h, sps.ChromaArrayType != 0, sliceType == 1);
            if ((nal[0] & 96) != 0) Marking(r, h.IsIdr);
            if (pps.EntropyCodingModeFlag && !intra) h.CabacInitIdc = r.UE("cabac_init_idc", 2);
            h.SliceQp = checked(pps.PicInitQp + r.SE("slice_qp_delta", -128, 127));
            if (h.SliceQp < -6 * ((int)sps.BitDepthLuma - 8) || h.SliceQp > 51) throw new InvalidDataException("SliceQPY is out of range.");
            if (sliceType == 3 || sliceType == 4)
            {
                if (sliceType == 3) r.Flag("sp_for_switch_flag");
                int qs = checked(pps.PicInitQs + r.SE("slice_qs_delta", -128, 127));
                if (qs < 0 || qs > 51) throw new InvalidDataException("SliceQSY is out of range.");
            }
            if (pps.DeblockingFilterControlPresentFlag)
            {
                h.DisableDeblockingFilterIdc = r.UE("disable_deblocking_filter_idc", 2);
                if (h.DisableDeblockingFilterIdc != 1) { r.SE("slice_alpha_c0_offset_div2", -6, 6); r.SE("slice_beta_offset_div2", -6, 6); }
            }
            // This is the end of slice_header(), before CABAC alignment or any slice_data().
            if (r.Bits.Remaining == 0) throw new InvalidDataException("Slice header has no following slice data / trailing bits.");
            r.Finish(h, false); return h;
        }

        private static void ListModifications(H264SyntaxReader r, string list)
        {
            if (!r.Flag("ref_pic_list_modification_flag_" + list)) return;
            for (int i = 0; i < 64; i++)
            {
                string name = "ref_pic_list_modification_" + list + "[" + i + "]";
                uint operation = r.UE(name + ".modification_of_pic_nums_idc", 3);
                if (operation == 3) return;
                if (operation < 2) r.UE(name + ".abs_diff_pic_num_minus1"); else r.UE(name + ".long_term_pic_num");
            }
            throw new InvalidDataException("Reference-list modification sequence has no terminator within the inspection limit.");
        }
        private static void Weights(H264SyntaxReader r, SliceHeader h, bool chroma, bool bSlice)
        {
            r.UE("luma_log2_weight_denom", 7); if (chroma) r.UE("chroma_log2_weight_denom", 7);
            for (int list = 0; list < (bSlice ? 2 : 1); list++)
                for (int i = 0; i < (list == 0 ? h.NumRefIdxL0Active : h.NumRefIdxL1Active); i++)
                {
                    string name = "pred_weight_l" + list + "[" + i + "]";
                    if (r.Flag(name + ".luma_weight_flag")) { r.SE(name + ".luma_weight", -128, 127); r.SE(name + ".luma_offset", -128, 127); }
                    if (chroma && r.Flag(name + ".chroma_weight_flag"))
                        for (int c = 0; c < 2; c++) { r.SE(name + ".chroma_weight[" + c + "]", -128, 127); r.SE(name + ".chroma_offset[" + c + "]", -128, 127); }
                }
        }
        private static void Marking(H264SyntaxReader r, bool idr)
        {
            if (idr) { r.Flag("no_output_of_prior_pics_flag"); r.Flag("long_term_reference_flag"); return; }
            if (!r.Flag("adaptive_ref_pic_marking_mode_flag")) return;
            for (int i = 0; i < 64; i++)
            {
                string name = "dec_ref_pic_marking[" + i + "]";
                uint operation = r.UE(name + ".memory_management_control_operation", 6);
                if (operation == 0) return;
                if (operation == 1 || operation == 3) r.UE(name + ".difference_of_pic_nums_minus1");
                if (operation == 2) r.UE(name + ".long_term_pic_num");
                if (operation == 3 || operation == 6) r.UE(name + ".long_term_frame_idx");
                if (operation == 4) r.UE(name + ".max_long_term_frame_idx_plus1");
            }
            throw new InvalidDataException("Reference-picture marking sequence has no terminator within the inspection limit.");
        }
    }
}
