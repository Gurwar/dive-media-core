using System;
using System.IO;

namespace Media.Avc
{
    public static class SequenceParameterSetParser
    {
        public static SequenceParameterSet Parse(byte[] nal)
        {
            var r = new H264SyntaxReader(nal, 7);
            var s = new SequenceParameterSet();
            s.ProfileIdc = r.U("profile_idc", 8);
            for (int i = 0; i < 6; i++) s.ConstraintFlags = (s.ConstraintFlags << 1) | (r.Flag("constraint_set" + i + "_flag") ? 1u : 0u);
            if (r.U("reserved_zero_2bits", 2) != 0) throw new InvalidDataException("SPS reserved bits are nonzero.");
            s.LevelIdc = r.U("level_idc", 8); s.Id = r.UE("seq_parameter_set_id", 31);
            bool high = s.ProfileIdc == 100 || s.ProfileIdc == 110 || s.ProfileIdc == 122 || s.ProfileIdc == 244 || s.ProfileIdc == 44;
            if (!high && s.ProfileIdc != 66 && s.ProfileIdc != 77 && s.ProfileIdc != 88)
                throw new NotSupportedException("SPS profile " + s.ProfileIdc + " is not supported by this syntax parser.");
            if (high)
            {
                s.ChromaFormatIdc = r.UE("chroma_format_idc", 3);
                if (s.ChromaFormatIdc == 3) s.SeparateColourPlaneFlag = r.Flag("separate_colour_plane_flag");
                s.BitDepthLuma = r.UE("bit_depth_luma_minus8", 6) + 8;
                s.BitDepthChroma = r.UE("bit_depth_chroma_minus8", 6) + 8;
                r.Flag("qpprime_y_zero_transform_bypass_flag");
                if (r.Flag("seq_scaling_matrix_present_flag"))
                    for (int i = 0; i < (s.ChromaFormatIdc == 3 ? 12 : 8); i++)
                        if (r.Flag("seq_scaling_list_present_flag[" + i + "]")) r.ScalingList("scaling_list[" + i + "]", i < 6 ? 16 : 64);
            }
            s.Log2MaxFrameNum = (int)r.UE("log2_max_frame_num_minus4", 12) + 4;
            s.PicOrderCntType = r.UE("pic_order_cnt_type", 2);
            if (s.PicOrderCntType == 0) s.Log2MaxPicOrderCntLsb = (int)r.UE("log2_max_pic_order_cnt_lsb_minus4", 12) + 4;
            else if (s.PicOrderCntType == 1)
            {
                s.DeltaPicOrderAlwaysZeroFlag = r.Flag("delta_pic_order_always_zero_flag");
                r.SE("offset_for_non_ref_pic"); r.SE("offset_for_top_to_bottom_field");
                uint count = r.UE("num_ref_frames_in_pic_order_cnt_cycle", 255);
                for (int i = 0; i < count; i++) r.SE("offset_for_ref_frame[" + i + "]");
            }
            s.MaxNumRefFrames = r.UE("max_num_ref_frames", 16);
            r.Flag("gaps_in_frame_num_value_allowed_flag");
            s.PicWidthInMbs = r.UE("pic_width_in_mbs_minus1", 65535) + 1;
            s.PicHeightInMapUnits = r.UE("pic_height_in_map_units_minus1", 65535) + 1;
            if ((long)s.PicWidthInMbs * s.PicHeightInMapUnits > 1048576) throw new NotSupportedException("SPS picture exceeds the macroblock inspection limit.");
            s.FrameMbsOnlyFlag = r.Flag("frame_mbs_only_flag");
            if (!s.FrameMbsOnlyFlag) s.MbAdaptiveFrameFieldFlag = r.Flag("mb_adaptive_frame_field_flag");
            r.Flag("direct_8x8_inference_flag");
            uint left = 0, right = 0, top = 0, bottom = 0;
            if (r.Flag("frame_cropping_flag"))
            {
                left = r.UE("frame_crop_left_offset", 1048576); right = r.UE("frame_crop_right_offset", 1048576);
                top = r.UE("frame_crop_top_offset", 1048576); bottom = r.UE("frame_crop_bottom_offset", 1048576);
            }
            int frameFactor = s.FrameMbsOnlyFlag ? 1 : 2;
            int cropX = s.ChromaArrayType == 0 || s.ChromaFormatIdc == 3 ? 1 : 2;
            int cropY = (s.ChromaArrayType == 0 || s.ChromaFormatIdc != 1 ? 1 : 2) * frameFactor;
            s.CodedWidth = checked((int)s.PicWidthInMbs * 16);
            s.CodedHeight = checked((int)s.PicHeightInMapUnits * 16 * frameFactor);
            s.Width = checked(s.CodedWidth - (int)(left + right) * cropX);
            s.Height = checked(s.CodedHeight - (int)(top + bottom) * cropY);
            s.CropLeft = checked((int)left * cropX); s.CropTop = checked((int)top * cropY);
            if (s.Width <= 0 || s.Height <= 0) throw new InvalidDataException("SPS cropping removes the entire picture.");
            if (r.Flag("vui_parameters_present_flag")) s.Vui = ReadVui(r);
            r.Finish(s, true); return s;
        }

        private static VideoUsabilityInformation ReadVui(H264SyntaxReader r)
        {
            var vui = new VideoUsabilityInformation();
            if (r.Flag("aspect_ratio_info_present_flag"))
            {
                vui.AspectRatioIdc = r.U("aspect_ratio_idc", 8);
                if (vui.AspectRatioIdc == 255)
                {
                    vui.SarWidth = r.U("sar_width", 16); vui.SarHeight = r.U("sar_height", 16);
                    if (vui.SarWidth == 0 || vui.SarHeight == 0) throw new InvalidDataException("Invalid extended sample aspect ratio.");
                }
                else
                {
                    uint[] widths = { 0, 1, 12, 10, 16, 40, 24, 20, 32, 80, 18, 15, 64, 160, 4, 3, 2 };
                    uint[] heights = { 0, 1, 11, 11, 11, 33, 11, 11, 11, 33, 11, 11, 33, 99, 3, 2, 1 };
                    if (vui.AspectRatioIdc >= widths.Length) throw new NotSupportedException("Reserved aspect_ratio_idc.");
                    vui.SarWidth = widths[vui.AspectRatioIdc]; vui.SarHeight = heights[vui.AspectRatioIdc];
                }
            }
            if (r.Flag("overscan_info_present_flag")) r.Flag("overscan_appropriate_flag");
            if (r.Flag("video_signal_type_present_flag"))
            {
                r.U("video_format", 3, 5); vui.FullRange = r.Flag("video_full_range_flag");
                if (r.Flag("colour_description_present_flag"))
                {
                    vui.ColourPrimaries = r.U("colour_primaries", 8); vui.TransferCharacteristics = r.U("transfer_characteristics", 8);
                    vui.MatrixCoefficients = r.U("matrix_coefficients", 8);
                }
            }
            if (r.Flag("chroma_loc_info_present_flag")) { r.UE("chroma_sample_loc_type_top_field", 5); r.UE("chroma_sample_loc_type_bottom_field", 5); }
            if (r.Flag("timing_info_present_flag"))
            {
                vui.NumUnitsInTick = r.U("num_units_in_tick", 32); vui.TimeScale = r.U("time_scale", 32);
                if (vui.NumUnitsInTick == 0 || vui.TimeScale == 0) throw new InvalidDataException("VUI clock values must be nonzero.");
                vui.FixedFrameRateFlag = r.Flag("fixed_frame_rate_flag");
            }
            bool nalHrd = r.Flag("nal_hrd_parameters_present_flag"); if (nalHrd) ReadHrd(r, "nal_hrd");
            bool vclHrd = r.Flag("vcl_hrd_parameters_present_flag"); if (vclHrd) ReadHrd(r, "vcl_hrd");
            if (nalHrd || vclHrd) r.Flag("low_delay_hrd_flag");
            r.Flag("pic_struct_present_flag");
            if (r.Flag("bitstream_restriction_flag"))
            {
                r.Flag("motion_vectors_over_pic_boundaries_flag"); r.UE("max_bytes_per_pic_denom", 16); r.UE("max_bits_per_mb_denom", 16);
                r.UE("log2_max_mv_length_horizontal", 16); r.UE("log2_max_mv_length_vertical", 16);
                vui.MaxNumReorderFrames = r.UE("max_num_reorder_frames", 16); vui.MaxDecFrameBuffering = r.UE("max_dec_frame_buffering", 16);
                if (vui.MaxNumReorderFrames > vui.MaxDecFrameBuffering) throw new InvalidDataException("VUI reorder depth exceeds the buffering depth.");
            }
            return vui;
        }

        private static void ReadHrd(H264SyntaxReader r, string prefix)
        {
            uint count = r.UE(prefix + ".cpb_cnt_minus1", 31) + 1;
            r.U(prefix + ".bit_rate_scale", 4); r.U(prefix + ".cpb_size_scale", 4);
            for (int i = 0; i < count; i++)
            {
                r.UE(prefix + ".bit_rate_value_minus1[" + i + "]"); r.UE(prefix + ".cpb_size_value_minus1[" + i + "]"); r.Flag(prefix + ".cbr_flag[" + i + "]");
            }
            r.U(prefix + ".initial_cpb_removal_delay_length_minus1", 5); r.U(prefix + ".cpb_removal_delay_length_minus1", 5);
            r.U(prefix + ".dpb_output_delay_length_minus1", 5); r.U(prefix + ".time_offset_length", 5);
        }
    }
}
