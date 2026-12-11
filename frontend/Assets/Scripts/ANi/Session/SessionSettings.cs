using System;

namespace ANi.Session
{
    /// <summary>
    /// セッション進行の調整値。音量まわりの値はすべて未実測の初期仮説なので、Inspector
    /// （または FE-P1-1 のキャリブレーション結果）で差し替える前提（docs/SPEC.md 1.2 節 2）。
    /// 属性は System 名前空間のものだけを使い、UnityEngine 無しでもテストできるようにしてある
    /// （Inspector での見出し・説明は Editor 側の描画で付けている）。
    /// </summary>
    [Serializable]
    public sealed class SessionSettings
    {
        // ---- INTRO ----

        /// <summary>背景だけを見せてからアバターの登場を始めるまでの秒数。</summary>
        public float introDelaySeconds = 0.2f;

        /// <summary>登場アニメーション（拡大＋フェードイン）の秒数。終わると TAUNT へ進む。</summary>
        public float entranceSeconds = 0.5f;

        /// <summary>登場開始から、出迎え・煽り音声を始めるまでの秒数。</summary>
        public float introVoiceDelaySeconds = 0.2f;

        // ---- TAUNT（Audio Barge-in）----

        /// <summary>
        /// アバター音声の再生中、割り込みに必要な RMS を「VAD 開始閾値 × この倍率」へ引き上げる。
        /// スピーカーから出た音声をマイクが拾って誤反応するのを防ぐ。1 で補正なし。
        /// </summary>
        public float bargeInPlaybackThresholdMultiplier = 3.0f;

        /// <summary>アバター音声の再生中、補正後の閾値以上がこの秒数続いたら割り込みとみなす。</summary>
        public float bargeInPlaybackConfirmSeconds = 0.15f;

        /// <summary>アバター音声が止まってからも、この秒数は再生中と同じ補正を続ける（残響対策）。</summary>
        public float bargeInPlaybackTailSeconds = 0.2f;

        /// <summary>未達で TAUNT に戻っている間、内部達成度が 1 秒あたりに減る量。0 で保持。</summary>
        public float tauntProgressDecayPerSecond = 0.05f;

        // ---- IMPACT（内部達成度）----

        /// <summary>発声強度 0 とみなす RMS。これ未満の区間は加算が比例して弱まる。</summary>
        public float intensityFloorRms = 0.015f;

        /// <summary>発声強度 1 とみなす RMS。</summary>
        public float intensityCeilingRms = 0.30f;

        /// <summary>発声強度 0（小さめの声）で出し続けたとき、達成度が 0 → 1 になるまでの秒数。</summary>
        public float secondsToFullAtFloor = 3.0f;

        /// <summary>発声強度 1（強い声）で出し続けたとき、達成度が 0 → 1 になるまでの秒数。</summary>
        public float secondsToFullAtCeiling = 1.2f;

        /// <summary>達成とみなす内部達成度（0〜1）。</summary>
        public float clearThreshold = 1.0f;

        /// <summary>この内部達成度から「強風しかめっ面」段階に入る。それ未満は「驚き」。</summary>
        public float windStageProgress = 0.35f;

        /// <summary>発声終了後、再発声を待つ猶予秒数。過ぎたら達成なら CRY、未達なら TAUNT へ。</summary>
        public float speechEndGraceSeconds = 1.2f;

        /// <summary>
        /// 達成後もこの秒数発声が続いたら CRY へ進める（環境音で発声判定が切れない場合の保険）。
        /// 0 以下で無効（発声が終わるまで待つ）。
        /// </summary>
        public float maxSecondsAfterClear = 8f;

        // ---- CRY ----

        /// <summary>泣き演出の最短秒数。音声・字幕が終わっていてもこの秒数は続ける。</summary>
        public float cryMinSeconds = 2.5f;

        /// <summary>泣き演出の最長秒数。音声が長くてもここで RESULT へ進む。0 以下で無効。</summary>
        public float cryMaxSeconds = 12f;

        /// <summary>負値や逆転した組み合わせを補正する。</summary>
        public void Sanitize()
        {
            introDelaySeconds = MathF.Max(introDelaySeconds, 0f);
            entranceSeconds = MathF.Max(entranceSeconds, 0f);
            introVoiceDelaySeconds = MathF.Max(introVoiceDelaySeconds, 0f);

            bargeInPlaybackThresholdMultiplier = MathF.Max(bargeInPlaybackThresholdMultiplier, 1f);
            bargeInPlaybackConfirmSeconds = MathF.Max(bargeInPlaybackConfirmSeconds, 0f);
            bargeInPlaybackTailSeconds = MathF.Max(bargeInPlaybackTailSeconds, 0f);
            tauntProgressDecayPerSecond = MathF.Max(tauntProgressDecayPerSecond, 0f);

            intensityFloorRms = MathF.Max(intensityFloorRms, 1e-6f);
            intensityCeilingRms = MathF.Max(intensityCeilingRms, intensityFloorRms * 1.01f);
            secondsToFullAtCeiling = MathF.Max(secondsToFullAtCeiling, 0.05f);
            secondsToFullAtFloor = MathF.Max(secondsToFullAtFloor, secondsToFullAtCeiling);
            clearThreshold = Clamp(clearThreshold, 0.01f, 1f);
            windStageProgress = Clamp(windStageProgress, 0f, 1f);
            speechEndGraceSeconds = MathF.Max(speechEndGraceSeconds, 0f);

            cryMinSeconds = MathF.Max(cryMinSeconds, 0f);
        }

        private static float Clamp(float value, float min, float max)
        {
            return value < min ? min : (value > max ? max : value);
        }
    }
}
