namespace ANi.Session
{
    /// <summary>
    /// セッション演出の 6 状態（docs/SPEC.md FE-P0-3）。
    /// </summary>
    public enum SessionState
    {
        /// <summary>起動・登場。背景のみ → アバターが登場する。</summary>
        Intro,

        /// <summary>出迎え・煽り・発声待機。発声を検知すると <see cref="Impact"/> へ割り込む。</summary>
        Taunt,

        /// <summary>叫び検知。発声している間、内部達成度を加算し段階リアクションを出す。</summary>
        Impact,

        /// <summary>発声終了・泣き演出。ここからマイクの発声判定を止める。</summary>
        Cry,

        /// <summary>決着。Good! と「もう一度」「終了」を出して入力を待つ。</summary>
        Result,

        /// <summary>終了待機。マイク入力を完全に止める。</summary>
        Ended,
    }

    /// <summary>
    /// <see cref="SessionState.Impact"/> 中のリアクション段階。内部達成度で切り替わる。
    /// </summary>
    public enum ImpactStage
    {
        /// <summary>Impact 以外。</summary>
        None,

        /// <summary>序盤: 驚き＋軽い揺れ。</summary>
        Surprised,

        /// <summary>中盤〜後半: 強風しかめっ面＋音量連動の傾き・揺れ・風圧エフェクト。</summary>
        Wind,
    }
}
