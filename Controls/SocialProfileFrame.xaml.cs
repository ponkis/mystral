using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Mystral.Services;

namespace Mystral.Controls;

public enum SocialProfilePresence
{
    Offline,
    Online,
    DoNotDisturb
}

public partial class SocialProfileFrame : UserControl
{
    private const int FrameSize = 139;
    private const int AnimatedFrameCount = 40;
    private const int FrameDurationMilliseconds = 42;

    private readonly ImageSource _offlineFrame;
    private readonly ImageSource _onlineFrameAnimation;
    private readonly ImageSource _doNotDisturbFrameAnimation;
    private SocialProfilePresence? _presence;
    private long _transitionId;

    public SocialProfileFrame()
    {
        InitializeComponent();

        _offlineFrame = IconImageSource.LoadSiteImage("Resources/Images/XLFrameOffline.png");
        _onlineFrameAnimation = IconImageSource.LoadSiteImage("Resources/Images/XLFrameActiveAnimation.png");
        _doNotDisturbFrameAnimation = IconImageSource.LoadSiteImage("Resources/Images/XLFrameDndAnimation.png");

        SetProfile(
            SocialProfilePresence.Offline,
            IconImageSource.LoadSiteImage("Resources/Images/placeholder_pfp.png"),
            animate: false);
    }

    public void SetProfile(SocialProfilePresence presence, ImageSource profilePicture, bool animate)
    {
        ArgumentNullException.ThrowIfNull(profilePicture);

        var transitionId = ++_transitionId;
        SetProfilePicture(profilePicture, animate, transitionId);

        // Aerochat's frame only reacts to actual status changes; refreshes that
        // keep the same presence must not restart or cut short a transition.
        if (_presence == presence)
        {
            return;
        }

        if (animate && _presence is { } previousPresence)
        {
            AnimatePresenceChange(previousPresence, presence);
        }
        else
        {
            BeginAnimation(OpacityProperty, null);
            ApplySettledPresence(presence);
        }

        _presence = presence;
    }

    private void SetProfilePicture(ImageSource profilePicture, bool animate, long transitionId)
    {
        if (ReferenceEquals(ProfilePictureImage.Source, profilePicture))
        {
            return;
        }

        if (animate)
        {
            AnimateProfilePicture(profilePicture, transitionId);
            return;
        }

        ProfilePictureImage.BeginAnimation(OpacityProperty, null);
        ProfilePictureImage.Source = profilePicture;
        ProfilePictureImage.Opacity = 1;
    }

    private void AnimateProfilePicture(ImageSource profilePicture, long transitionId)
    {
        if (ReferenceEquals(ProfilePictureImage.Source, profilePicture))
        {
            ProfilePictureImage.Opacity = 1;
            return;
        }

        ProfilePictureImage.Opacity = 0;
        var fadeOut = new DoubleAnimation(
            fromValue: 1,
            toValue: 0,
            duration: TimeSpan.FromMilliseconds(150));
        fadeOut.Completed += (_, _) =>
        {
            if (transitionId != _transitionId)
            {
                return;
            }

            ProfilePictureImage.Source = profilePicture;
            ProfilePictureImage.Opacity = 1;
            ProfilePictureImage.BeginAnimation(
                OpacityProperty,
                new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                });
        };
        ProfilePictureImage.BeginAnimation(OpacityProperty, fadeOut);
    }

    private void AnimatePresenceChange(SocialProfilePresence previousPresence, SocialProfilePresence newPresence)
    {
        // Match Aerochat's ProfilePictureFrame: active and DND presences always
        // use their non-looping animation sheets, including as outgoing/settled
        // sources, and both tiles restart from frame zero on a presence flip.
        var wasAnimated = IsAnimatedPresence(previousPresence);
        var isAnimated = IsAnimatedPresence(newPresence);
        var previousSource = GetFrameSource(previousPresence);
        var nextSource = GetFrameSource(newPresence);

        SetFrameSource(FrontFrameImage, previousSource);
        FrontFrameImage.BeginAnimation(OpacityProperty, null);
        FrontFrameTranslate.BeginAnimation(TranslateTransform.XProperty, null);
        FrontFrameTranslate.X = 0;
        FrontFrameImage.Opacity = 1;

        SetFrameSource(BackFrameImage, nextSource);
        BackFrameImage.BeginAnimation(OpacityProperty, null);
        BackFrameTranslate.BeginAnimation(TranslateTransform.XProperty, null);
        BackFrameTranslate.X = 0;
        BackFrameImage.Opacity = 0;

        var newFrameCount = isAnimated ? GetFrameCount(nextSource) : 1;
        var halfTimeMilliseconds = newFrameCount * FrameDurationMilliseconds / 2.0;
        var crossFadeDelayMilliseconds = wasAnimated
            ? halfTimeMilliseconds
            : halfTimeMilliseconds / 2.0;
        var crossFadeDelay = TimeSpan.FromMilliseconds(crossFadeDelayMilliseconds);
        var crossFadeDuration = TimeSpan.FromMilliseconds(halfTimeMilliseconds / 2.0);

        FrontFrameImage.BeginAnimation(
            OpacityProperty,
            new DoubleAnimation(1, 0, crossFadeDuration)
            {
                BeginTime = crossFadeDelay,
                FillBehavior = FillBehavior.HoldEnd
            });
        BackFrameImage.BeginAnimation(
            OpacityProperty,
            new DoubleAnimation(0, 1, crossFadeDuration)
            {
                BeginTime = crossFadeDelay,
                FillBehavior = FillBehavior.HoldEnd
            });

        var currentOpacity = Opacity;
        var targetOpacity = GetTargetOpacity(newPresence);
        Opacity = targetOpacity;
        BeginAnimation(
            OpacityProperty,
            new DoubleAnimation(
                currentOpacity,
                targetOpacity,
                TimeSpan.FromSeconds(1))
            {
                FillBehavior = FillBehavior.HoldEnd
            });

        // Aerochat resets the outgoing tile too, so a formerly-animated frame
        // replays its sheet while it fades instead of freezing on frame zero.
        if (wasAnimated)
        {
            FrontFrameTranslate.BeginAnimation(
                TranslateTransform.XProperty,
                CreateSpriteAnimation(GetFrameCount(previousSource)));
        }

        if (isAnimated)
        {
            BackFrameTranslate.BeginAnimation(
                TranslateTransform.XProperty,
                CreateSpriteAnimation(newFrameCount));
        }
    }

    private static DoubleAnimationUsingKeyFrames CreateSpriteAnimation(int frameCount)
    {
        var spriteAnimation = new DoubleAnimationUsingKeyFrames
        {
            Duration = TimeSpan.FromMilliseconds(frameCount * FrameDurationMilliseconds),
            FillBehavior = FillBehavior.HoldEnd
        };
        for (var frame = 0; frame < frameCount; frame++)
        {
            spriteAnimation.KeyFrames.Add(new DiscreteDoubleKeyFrame(
                -frame * FrameSize,
                KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(frame * FrameDurationMilliseconds))));
        }

        return spriteAnimation;
    }

    private void ApplySettledPresence(SocialProfilePresence presence)
    {
        StopFrameAnimations();
        Opacity = GetTargetOpacity(presence);
        SetFrameSource(BackFrameImage, GetFrameSource(presence));
        BackFrameImage.Opacity = 1;
        BackFrameTranslate.X = 0;
        SetFrameSource(FrontFrameImage, null);
        FrontFrameImage.Opacity = 0;
        FrontFrameTranslate.X = 0;
    }

    private ImageSource GetFrameSource(SocialProfilePresence presence)
    {
        return presence switch
        {
            SocialProfilePresence.Online => _onlineFrameAnimation,
            SocialProfilePresence.DoNotDisturb => _doNotDisturbFrameAnimation,
            _ => _offlineFrame
        };
    }

    private static bool IsAnimatedPresence(SocialProfilePresence presence) =>
        presence != SocialProfilePresence.Offline;

    private static double GetTargetOpacity(SocialProfilePresence presence) =>
        presence == SocialProfilePresence.Offline ? 0.5 : 1;

    private static int GetFrameCount(ImageSource source)
    {
        return source is BitmapSource bitmap && bitmap.PixelWidth >= FrameSize
            ? Math.Max(1, bitmap.PixelWidth / FrameSize)
            : AnimatedFrameCount;
    }

    private static void SetFrameSource(Image image, ImageSource? source)
    {
        image.Source = source;
        if (source is BitmapSource bitmap)
        {
            // Aerochat's AnimatedTileImage deliberately uses pixel dimensions
            // instead of DPI-derived WPF dimensions so every 139px sprite step
            // lands on an exact frame boundary.
            image.Width = bitmap.PixelWidth;
            image.Height = bitmap.PixelHeight;
            return;
        }

        image.ClearValue(WidthProperty);
        image.ClearValue(HeightProperty);
    }

    private void StopFrameAnimations()
    {
        BackFrameImage.BeginAnimation(OpacityProperty, null);
        FrontFrameImage.BeginAnimation(OpacityProperty, null);
        BackFrameTranslate.BeginAnimation(TranslateTransform.XProperty, null);
        FrontFrameTranslate.BeginAnimation(TranslateTransform.XProperty, null);
    }
}
