using System;
using UnityEngine;

namespace ANi.Avatar
{
    /// <summary>アバターの「気分」。状態ごとに基本ポーズと動き方が切り替わる。</summary>
    public enum AvatarMood
    {
        /// <summary>待機（終了画面など）。</summary>
        Idle,

        /// <summary>煽り待機（INTRO / TAUNT）。</summary>
        Taunt,

        /// <summary>驚き（IMPACT の最初）。</summary>
        Surprised,

        /// <summary>強風しかめっ面（IMPACT の後半）。</summary>
        Wind,

        /// <summary>泣き（CRY）。</summary>
        Cry,

        /// <summary>労い（RESULT）。</summary>
        Result,
    }

    /// <summary>
    /// 気分 1 つぶんの基本ポーズ。ここで決めた値へばねで移り、その上に揺れ・視線・震えなどの動きが重なる。
    /// 角度は Live2D パラメータの単位（顔 ±30 / 体 ±10）、それ以外は -1〜1 または 0〜1。
    /// </summary>
    [Serializable]
    public sealed class MoodPose
    {
        [Header("顔・体の向き（度）")]
        [Tooltip("顔の左右の向き（ParamAngleX）。正で画面の右を向きます。")]
        [Range(-30f, 30f)] public float headX;

        [Tooltip("顔の上下の向き（ParamAngleY）。正で上を向き、負でうつむきます。")]
        [Range(-30f, 30f)] public float headY;

        [Tooltip("首の傾げ（ParamAngleZ）。")]
        [Range(-30f, 30f)] public float headZ;

        [Tooltip("体の左右の向き（ParamBodyAngleX）。")]
        [Range(-10f, 10f)] public float bodyX;

        [Tooltip("体の前後・上下（ParamBodyAngleY）。")]
        [Range(-10f, 10f)] public float bodyY;

        [Tooltip("体の傾き（ParamBodyAngleZ）。")]
        [Range(-10f, 10f)] public float bodyZ;

        [Header("眉（-1〜1）")]
        [Tooltip("左眉の上下（ParamBrowLY）。正で上がります。")]
        [Range(-1f, 1f)] public float browLY;

        [Tooltip("右眉の上下（ParamBrowRY）。左右で差をつけると片眉を上げた表情になります。")]
        [Range(-1f, 1f)] public float browRY;

        [Tooltip("眉の角度（ParamBrowLAngle / RAngle）。負で八の字の困り眉、正でつり上がった怒り眉。")]
        [Range(-1f, 1f)] public float browAngle;

        [Tooltip("眉の変形（ParamBrowLForm / RForm）。負でしかめた形。")]
        [Range(-1f, 1f)] public float browForm;

        [Tooltip("眉の左右の寄り（ParamBrowLX / RX）。")]
        [Range(-1f, 1f)] public float browX;

        [Header("目・口")]
        [Tooltip("左目の開き具合の倍率。まばたきの結果に掛けます（1 でそのまま、0 で閉じる、1 より大きいと見開く）。")]
        [Range(0f, 1.5f)] public float eyeLOpen = 1f;

        [Tooltip("右目の開き具合の倍率。")]
        [Range(0f, 1.5f)] public float eyeROpen = 1f;

        [Tooltip("目の笑い（ParamEyeLSmile / RSmile）。")]
        [Range(0f, 1f)] public float eyeSmile;

        [Tooltip("視線の上下の基準（ParamEyeBallY）。負で伏し目。")]
        [Range(-1f, 1f)] public float gazeY;

        [Tooltip("口の形（ParamMouthForm）。正で笑み、負でへの字。")]
        [Range(-1f, 1f)] public float mouthForm;

        [Tooltip("口を最低これだけ開ける（ParamMouthOpenY）。リップシンクのほうが大きければそちらを優先します。")]
        [Range(0f, 1f)] public float mouthOpen;

        [Header("頬・涙・腕（0〜1）")]
        [Tooltip("照れ（ParamCheek）。")]
        [Range(0f, 1f)] public float cheek;

        [Tooltip("涙目（teareyes）。強風の間は「強風」の設定で進行度に応じて増えます。")]
        [Range(0f, 1f)] public float tears;

        [Tooltip("煽り腕（arm）。")]
        [Range(0f, 1f)] public float arm;

        [Header("ゆらぎの量（1 が標準）")]
        [Tooltip("体の揺れ・首の傾げの大きさ。0 でこの気分の間は止めます。")]
        [Range(0f, 2f)] public float sway = 1f;

        [Tooltip("体の揺れの速さ。")]
        [Range(0.25f, 3f)] public float swaySpeed = 1f;

        [Tooltip("視線が動く大きさ。0 で正面を見続けます。")]
        [Range(0f, 1.5f)] public float gaze = 1f;
    }

    /// <summary>ばね（行き過ぎて戻る動き）の速さと弾み。</summary>
    [Serializable]
    public sealed class SpringTuning
    {
        [Tooltip("顔の向きが新しいポーズへ移る速さ（Hz）。大きいほど素早く動きます。")]
        [Range(0.5f, 6f)] public float headFrequency = 2.2f;

        [Tooltip("顔の向きの弾み（減衰比）。小さいほど行き過ぎて揺れ、髪がよく跳ねます。1 で行き過ぎなし。")]
        [Range(0.2f, 1.2f)] public float headDamping = 0.5f;

        [Tooltip("体の向きが新しいポーズへ移る速さ（Hz）。")]
        [Range(0.5f, 6f)] public float bodyFrequency = 1.7f;

        [Tooltip("体の向きの弾み（減衰比）。")]
        [Range(0.2f, 1.2f)] public float bodyDamping = 0.55f;

        [Tooltip("眉・目・口・腕が新しい表情へ移る速さ（Hz）。")]
        [Range(1f, 10f)] public float faceFrequency = 4.5f;

        [Tooltip("眉・目・口・腕の弾み（減衰比）。小さいと眉が跳ねます。")]
        [Range(0.3f, 1.2f)] public float faceDamping = 0.62f;

        [Tooltip("ビクッ・しゃくり上げなど、瞬間的な反応の揺れの速さ（Hz）。")]
        [Range(1f, 8f)] public float reactionFrequency = 2.8f;

        [Tooltip("瞬間的な反応の弾み（減衰比）。小さいほど余韻が長く残ります。")]
        [Range(0.15f, 1.2f)] public float reactionDamping = 0.34f;

        [Tooltip("照れ・涙が増えるときの時定数（秒）。")]
        [Range(0.05f, 3f)] public float blushSeconds = 0.5f;

        [Tooltip("照れ・涙が引くときの時定数（秒）。")]
        [Range(0.05f, 5f)] public float drySeconds = 1.1f;
    }

    /// <summary>常時の体の揺れ・首の傾げ。髪とツインテールの物理演算を動かし続ける元になる。</summary>
    [Serializable]
    public sealed class SwayTuning
    {
        [Tooltip("体が左右に 1 往復する秒数。")]
        [Range(1.5f, 12f)] public float periodSeconds = 4.4f;

        [Tooltip("体の左右の揺れ（ParamBodyAngleX・度）。")]
        [Range(0f, 10f)] public float bodySwayX = 3.2f;

        [Tooltip("体の傾きの揺れ（ParamBodyAngleZ・度）。")]
        [Range(0f, 10f)] public float bodySwayZ = 2.6f;

        [Tooltip("体の上下の揺れ（ParamBodyAngleY・度）。")]
        [Range(0f, 10f)] public float bodyBobY = 0.6f;

        [Tooltip("体の揺れにつられる顔の左右の揺れ（ParamAngleX・度）。")]
        [Range(0f, 20f)] public float headSwayX = 5f;

        [Tooltip("体の揺れにつられる首の傾き（ParamAngleZ・度）。")]
        [Range(0f, 20f)] public float headSwayZ = 3.5f;

        [Tooltip("不規則な顔の揺らぎ（度）。")]
        [Range(0f, 15f)] public float headNoise = 3f;

        [Tooltip("不規則な揺らぎの速さ。")]
        [Range(0.05f, 2f)] public float headNoiseSpeed = 0.4f;

        [Tooltip("髪の物理演算に足す、そよ風の強さ（重力を 1 としたときの横向きの力）。顔や体は動かさず、髪とツインテールだけを揺らし続けます。0 で無効。")]
        [Range(0f, 1f)] public float hairBreeze = 0.15f;

        [Tooltip("そよ風の変化の速さ。")]
        [Range(0.05f, 4f)] public float hairBreezeSpeed = 0.9f;

        [Tooltip("時々入る首傾げの大きさ（ParamAngleZ・度）。")]
        [Range(0f, 25f)] public float tiltDegrees = 8f;

        [Tooltip("首傾げを切り替える間隔（秒）の最小。")]
        [Range(0.5f, 15f)] public float tiltIntervalMin = 2.4f;

        [Tooltip("首傾げを切り替える間隔（秒）の最大。")]
        [Range(0.5f, 15f)] public float tiltIntervalMax = 5.2f;
    }

    /// <summary>視線（目玉）の動き。</summary>
    [Serializable]
    public sealed class GazeTuning
    {
        [Tooltip("視線を移す間隔（秒）の最小。")]
        [Range(0.2f, 10f)] public float intervalMin = 0.9f;

        [Tooltip("視線を移す間隔（秒）の最大。")]
        [Range(0.2f, 10f)] public float intervalMax = 2.8f;

        [Tooltip("視線が左右に動く範囲（ParamEyeBallX）。")]
        [Range(0f, 1f)] public float rangeX = 0.7f;

        [Tooltip("視線が上下に動く範囲（ParamEyeBallY）。")]
        [Range(0f, 1f)] public float rangeY = 0.3f;

        [Tooltip("視線を移すとき、正面（プレイヤー）を見る確率。")]
        [Range(0f, 1f)] public float lookAtViewerChance = 0.5f;

        [Tooltip("視線の方向へ顔がついていく量（度）。")]
        [Range(0f, 20f)] public float headFollowDegrees = 5f;

        [Tooltip("目玉が動く速さ（Hz）。")]
        [Range(1f, 15f)] public float frequency = 7f;
    }

    /// <summary>煽り待機（INTRO / TAUNT）の動き。</summary>
    [Serializable]
    public sealed class TauntTuning
    {
        [Tooltip("くすくす笑いのリズム 1 周期の秒数（クイクイと 2 回弾んで、少し休みます）。")]
        [Range(0.4f, 5f)] public float beatPeriod = 1.6f;

        [Tooltip("リズムに合わせて体が弾む量（ParamBodyAngleY・度）。")]
        [Range(0f, 6f)] public float beatBodyBob = 0.8f;

        [Tooltip("リズムに合わせて首が小さく振れる量（ParamAngleZ・度）。")]
        [Range(0f, 10f)] public float beatHeadTilt = 2.5f;

        [Tooltip("リズムに合わせて煽り腕（arm）を戻す量。arm が腕の差分の切り替え（半透明で入れ替わる）になっている"
            + "モデルでは 0 のままにします。腕が連続して動くモデルなら 0.2〜0.4 でクイクイ動きます。")]
        [Range(0f, 1f)] public float armBeatAmount;

        [Tooltip("眉をピクッと上げる大きさ。")]
        [Range(0f, 1f)] public float browFlickStrength = 0.55f;

        [Tooltip("眉をピクッと上げる 1 回の秒数。")]
        [Range(0.15f, 1.5f)] public float browFlickSeconds = 0.5f;

        [Tooltip("眉を動かす間隔（秒）の最小。")]
        [Range(0.3f, 10f)] public float browFlickIntervalMin = 1.4f;

        [Tooltip("眉を動かす間隔（秒）の最大。")]
        [Range(0.3f, 10f)] public float browFlickIntervalMax = 3.4f;

        [Tooltip("セリフの声に合わせて顔を小さく振る量（度）。")]
        [Range(0f, 15f)] public float speechNodDegrees = 4.5f;

        [Tooltip("セリフの声に合わせて眉が上がる量。")]
        [Range(0f, 1f)] public float speechBrow = 0.3f;

        [Tooltip("セリフの声に合わせて体が弾む量（度）。")]
        [Range(0f, 6f)] public float speechBodyBob = 0.5f;
    }

    /// <summary>驚き（IMPACT の最初）でビクッとする大きさ。値は「どれだけ振れるか」の頂点。</summary>
    [Serializable]
    public sealed class SurpriseTuning
    {
        [Tooltip("顔が跳ね上がる量（ParamAngleY・度）。")]
        [Range(0f, 30f)] public float headUp = 13f;

        [Tooltip("体が後ろへ引く量（ParamBodyAngleY・度）。")]
        [Range(0f, 10f)] public float bodyBack = 6f;

        [Tooltip("首が横へ振れる量（ParamAngleZ・度）。髪とツインテールが跳ねる主な原因です。")]
        [Range(0f, 30f)] public float headSide = 10f;

        [Tooltip("顔が横へ振れる量（ParamAngleX・度）。")]
        [Range(0f, 30f)] public float headTurn = 8f;

        [Tooltip("体が横へ振れる量（ParamBodyAngleZ・度）。")]
        [Range(0f, 10f)] public float bodySide = 4f;
    }

    /// <summary>強風しかめっ面（IMPACT の後半）。声の強さに連動する。</summary>
    [Serializable]
    public sealed class WindTuning
    {
        [Tooltip("声が小さくても出す風の最低の強さ。声が大きいほど 1 に近づきます。")]
        [Range(0f, 1f)] public float minimumLevel = 0.35f;

        [Tooltip("風が強まるときの追従（時定数・秒）。")]
        [Range(0.01f, 1f)] public float attackSeconds = 0.1f;

        [Tooltip("風が弱まるときの追従（時定数・秒）。")]
        [Range(0.01f, 2f)] public float releaseSeconds = 0.35f;

        [Header("最大風のときの傾き（度・符号で向きが変わります）")]
        [Tooltip("顔が横を向く量（ParamAngleX）。")]
        [Range(-30f, 30f)] public float headLeanX = -7f;

        [Tooltip("顔がのけぞる量（ParamAngleY）。")]
        [Range(-30f, 30f)] public float headLeanY = 7f;

        [Tooltip("首が傾く量（ParamAngleZ）。")]
        [Range(-30f, 30f)] public float headLeanZ = -10f;

        [Tooltip("体が横へ流れる量（ParamBodyAngleX）。")]
        [Range(-10f, 10f)] public float bodyLeanX = -4f;

        [Tooltip("体がのけぞる量（ParamBodyAngleY）。")]
        [Range(-10f, 10f)] public float bodyLeanY = 4f;

        [Tooltip("体が傾く量（ParamBodyAngleZ）。")]
        [Range(-10f, 10f)] public float bodyLeanZ = -6f;

        [Header("震え・突風")]
        [Tooltip("細かい震えの大きさ（度）。")]
        [Range(0f, 10f)] public float trembleDegrees = 3.2f;

        [Tooltip("細かい震えの速さ（Hz）。")]
        [Range(2f, 25f)] public float trembleFrequency = 11f;

        [Tooltip("風の強さが不規則に強まったり弱まったりする量。")]
        [Range(0f, 1f)] public float gustAmount = 0.3f;

        [Tooltip("突風の変化の速さ。")]
        [Range(0.1f, 4f)] public float gustSpeed = 0.9f;

        [Tooltip("髪の物理演算に直接かける風の強さ（重力を 1 としたときの横向きの力。正で画面左へなびく）。"
            + "0 で顔・体の動きだけで髪を揺らします。大きすぎると髪のパラメータが振り切れて動きが止まって見えます。")]
        [Range(-4f, 4f)] public float hairWind = 0.6f;

        [Header("涙")]
        [Tooltip("この進行度（内部達成度 0〜1）から涙が増え始めます。")]
        [Range(0f, 1f)] public float tearsStartProgress = 0.35f;

        [Tooltip("涙が増え始める時点の涙目（teareyes）。")]
        [Range(0f, 1f)] public float tearsAtStart = 0.1f;

        [Tooltip("進行度が 1 に届いたときの涙目（teareyes）。")]
        [Range(0f, 1f)] public float tearsAtFull = 0.75f;
    }

    /// <summary>泣き（CRY）の動き。</summary>
    [Serializable]
    public sealed class CryTuning
    {
        [Tooltip("いやいやと首を振る大きさ（ParamAngleX・度）。")]
        [Range(0f, 20f)] public float headShakeDegrees = 5f;

        [Tooltip("首を 1 往復振る秒数。")]
        [Range(0.4f, 6f)] public float headShakePeriod = 1.5f;

        [Tooltip("しゃくり上げで肩が跳ねる量（ParamBodyAngleY・度）。")]
        [Range(0f, 10f)] public float sobDegrees = 2.6f;

        [Tooltip("しゃくり上げの間隔（秒）の最小。")]
        [Range(0.3f, 5f)] public float sobIntervalMin = 0.7f;

        [Tooltip("しゃくり上げの間隔（秒）の最大。")]
        [Range(0.3f, 5f)] public float sobIntervalMax = 1.3f;

        [Tooltip("しくしく震える大きさ（度）。")]
        [Range(0f, 6f)] public float trembleDegrees = 1.3f;

        [Tooltip("しくしく震える速さ（Hz）。")]
        [Range(2f, 25f)] public float trembleFrequency = 9f;
    }

    /// <summary>労い（RESULT）の動き。</summary>
    [Serializable]
    public sealed class ResultTuning
    {
        [Tooltip("うなずきの深さ（ParamAngleY・度）。")]
        [Range(0f, 25f)] public float nodDegrees = 9f;

        [Tooltip("うなずき 1 回の秒数。")]
        [Range(0.2f, 2f)] public float nodSeconds = 0.5f;

        [Tooltip("1 度にうなずく回数。")]
        [Range(1, 4)] public int nodCount = 2;

        [Tooltip("RESULT に入ってから最初にうなずくまでの秒数。")]
        [Range(0f, 5f)] public float firstNodDelay = 0.6f;

        [Tooltip("次にうなずくまでの間隔（秒）の最小。")]
        [Range(0.5f, 15f)] public float nodIntervalMin = 2.4f;

        [Tooltip("次にうなずくまでの間隔（秒）の最大。")]
        [Range(0.5f, 15f)] public float nodIntervalMax = 4f;

        [Tooltip("うなずく瞬間に目を細める量（0 で細めない、1 で閉じる）。")]
        [Range(0f, 1f)] public float nodEyeClose = 0.9f;
    }

    /// <summary>
    /// 体ごとの動き（モデルのルート Transform を動かす量）。顔の上下・体の向きのパラメータに見た目の変化が無い
    /// モデルでも、うなずき・しゃくり上げ・体の揺れが見えるようにする。パラメータで動くモデルなら 0 にしてよい。
    /// </summary>
    [Serializable]
    public sealed class RootMotionTuning
    {
        [Tooltip("体の上下 1 度あたり、モデル全体を上下に動かす量（画面の高さに対する %）。うなずき・しゃくり上げ・弾みが見えます。")]
        [Range(0f, 0.6f)] public float verticalPercentPerDegree = 0.19f;

        [Tooltip("顔の上下（うなずき・うつむき）を、体の上下の何割ぶんとして体ごとの動きに含めるか。")]
        [Range(0f, 1f)] public float headShare = 0.5f;

        [Tooltip("体の左右 1 度あたり、モデル全体を左右に動かす量（画面の高さに対する %）。")]
        [Range(0f, 0.6f)] public float horizontalPercentPerDegree = 0.12f;

        [Tooltip("体の傾き 1 度あたり、モデル全体を傾ける量（度）。画面下端の中央が基点です。")]
        [Range(0f, 1f)] public float tiltPerDegree = 0.22f;
    }

    /// <summary>
    /// プロシージャルモーションの調整値一式。すべて Inspector から変更でき、再生中の変更もそのまま反映される。
    /// 初期値はオリジナルモデル（mesugaki）の見た目に合わせた目安で、実機での体感に合わせて調整する前提。
    /// </summary>
    [Serializable]
    public sealed class AvatarMotionSettings
    {
        [Header("全体")]
        [Tooltip("動き全体の大きさ（揺れ・震え・反応）。基本ポーズには掛かりません。0 で動きを止め、ポーズだけになります。")]
        [Range(0f, 2f)] public float strength = 1f;

        [Tooltip("動き全体の速さ（揺れの周期・視線や眉の間隔）。")]
        [Range(0.25f, 2f)] public float speed = 1f;

        [Header("動き方")]
        public SpringTuning springs = new SpringTuning();
        public SwayTuning sway = new SwayTuning();
        public GazeTuning gaze = new GazeTuning();
        public TauntTuning taunt = new TauntTuning();
        public SurpriseTuning surprise = new SurpriseTuning();
        public WindTuning wind = new WindTuning();
        public CryTuning cry = new CryTuning();
        public ResultTuning result = new ResultTuning();
        public RootMotionTuning rootMotion = new RootMotionTuning();

        [Header("気分ごとの基本ポーズ")]
        [Tooltip("待機（終了画面など）。")]
        public MoodPose idlePose = new MoodPose
        {
            sway = 0.6f,
            swaySpeed = 0.8f,
            gaze = 0.6f,
        };

        [Tooltip("煽り待機（INTRO / TAUNT）。片眉を上げたニヤリ顔で、口元に手を当てる。")]
        public MoodPose tauntPose = new MoodPose
        {
            headZ = 3f,
            browLY = 0.5f,
            browRY = -0.1f,
            browAngle = 0.3f,
            eyeLOpen = 1f,
            eyeROpen = 1f,
            eyeSmile = 0.3f,
            mouthForm = 1f,
            arm = 1f,
            sway = 1f,
            swaySpeed = 1f,
            gaze = 1f,
        };

        [Tooltip("驚き（IMPACT の最初）。目を見開き、眉を跳ね上げ、口をぽかんと開ける。")]
        public MoodPose surprisedPose = new MoodPose
        {
            headY = 6f,
            bodyY = 3f,
            browLY = 1f,
            browRY = 1f,
            browAngle = -0.2f,
            eyeLOpen = 1.5f,
            eyeROpen = 1.5f,
            mouthForm = 0f,
            mouthOpen = 0.75f,
            sway = 0.25f,
            swaySpeed = 1.6f,
            gaze = 0f,
        };

        [Tooltip("強風しかめっ面（IMPACT の後半）。ここに「強風」の傾きと震えが声の強さぶん重なる。")]
        public MoodPose windPose = new MoodPose
        {
            headY = 2f,
            browLY = -0.8f,
            browRY = -0.8f,
            browAngle = 1f,
            browForm = -0.4f,
            browX = 0.5f,
            eyeLOpen = 0f,
            eyeROpen = 0.45f,
            mouthForm = -1f,
            mouthOpen = 0.3f,
            cheek = 0.3f,
            sway = 0.2f,
            swaySpeed = 1.8f,
            gaze = 0f,
        };

        [Tooltip("泣き（CRY）。うつむいて八の字の困り眉、涙目は全開。")]
        public MoodPose cryPose = new MoodPose
        {
            headY = -12f,
            headZ = 5f,
            bodyY = -4f,
            browLY = -0.3f,
            browRY = -0.3f,
            browAngle = -1f,
            browForm = -1f,
            eyeLOpen = 0.5f,
            eyeROpen = 0.5f,
            gazeY = -0.5f,
            mouthForm = -1f,
            cheek = 0.7f,
            tears = 1f,
            sway = 0.35f,
            swaySpeed = 0.7f,
            gaze = 0.25f,
        };

        [Tooltip("労い（RESULT）。顔を上げて照れながら微笑む。")]
        public MoodPose resultPose = new MoodPose
        {
            headY = 4f,
            headZ = -6f,
            bodyY = 1f,
            browLY = 0.2f,
            browRY = 0.2f,
            browAngle = -0.3f,
            browForm = 0.3f,
            eyeLOpen = 1f,
            eyeROpen = 1f,
            eyeSmile = 1f,
            mouthForm = 1f,
            cheek = 1f,
            sway = 0.7f,
            swaySpeed = 0.8f,
            gaze = 0.35f,
        };

        /// <summary>指定した気分の基本ポーズ（未設定なら待機のポーズ、それも無ければ既定値）。</summary>
        public MoodPose PoseFor(AvatarMood mood)
        {
            MoodPose pose;
            switch (mood)
            {
                case AvatarMood.Taunt: pose = tauntPose; break;
                case AvatarMood.Surprised: pose = surprisedPose; break;
                case AvatarMood.Wind: pose = windPose; break;
                case AvatarMood.Cry: pose = cryPose; break;
                case AvatarMood.Result: pose = resultPose; break;
                default: pose = idlePose; break;
            }

            return pose ?? idlePose ?? DefaultPose;
        }

        private static readonly MoodPose DefaultPose = new MoodPose();

        /// <summary>null になった入れ子の設定を既定値で埋め、最小・最大の逆転を直す。</summary>
        public void Sanitize()
        {
            springs ??= new SpringTuning();
            sway ??= new SwayTuning();
            gaze ??= new GazeTuning();
            taunt ??= new TauntTuning();
            surprise ??= new SurpriseTuning();
            wind ??= new WindTuning();
            cry ??= new CryTuning();
            result ??= new ResultTuning();
            rootMotion ??= new RootMotionTuning();
            idlePose ??= new MoodPose();
            tauntPose ??= new MoodPose();
            surprisedPose ??= new MoodPose();
            windPose ??= new MoodPose();
            cryPose ??= new MoodPose();
            resultPose ??= new MoodPose();

            if (strength < 0f) strength = 0f;
            if (speed < 0.01f) speed = 0.01f;

            if (sway.tiltIntervalMax < sway.tiltIntervalMin) sway.tiltIntervalMax = sway.tiltIntervalMin;
            if (gaze.intervalMax < gaze.intervalMin) gaze.intervalMax = gaze.intervalMin;
            if (taunt.browFlickIntervalMax < taunt.browFlickIntervalMin) taunt.browFlickIntervalMax = taunt.browFlickIntervalMin;
            if (cry.sobIntervalMax < cry.sobIntervalMin) cry.sobIntervalMax = cry.sobIntervalMin;
            if (result.nodIntervalMax < result.nodIntervalMin) result.nodIntervalMax = result.nodIntervalMin;
            if (result.nodCount < 1) result.nodCount = 1;
        }
    }
}
