import { useRef, useState, type ChangeEvent, type FormEvent } from 'react'
import type { AccountProfile, AudioAnalysisStatus, GenreLookupStatus, WithAccessToken } from './api'
import { InviteManager } from './InviteManager'
import { AccountManagerCard } from './AccountManagerCard'
import { Avatar } from './Avatar'
import { Icon, type IconName } from './Icon'
import { ServerUpdateCard } from './ServerUpdateCard'
import { AudioAnalysisCard } from './AudioAnalysisCard'
import { OfflineDownloadsCard } from './OfflineDownloadsCard'
import { getOfflinePlaylists, offlineDownloadsSupported } from './offline'
import { LibraryLocationCard } from './LibraryLocationCard'
import { ServerSyncCard } from './ServerSyncCard'
import { ConnectDeviceCard } from './ConnectDeviceCard'
import { SessionsCard } from './SessionsCard'
import { ScrobblingCard } from './ScrobblingCard'
import { PlaybackSettingsCard } from './PlaybackSettingsCard'
import { RadioDjSettingsCard } from './RadioDjSettingsCard'
import { AdminRadioDjCard } from './AdminRadioDjCard'
import { EqualizerCard } from './EqualizerCard'
import { KeybindSettingsCard } from './KeybindSettingsCard'
import { TasteProfileCard } from './TasteProfileCard'

type ProfileTab = 'account' | 'downloads' | 'equalizer' | 'keybinds' | 'library' | 'server'

function tabIcon(name: ProfileTab): IconName {
  switch (name) {
    case 'account':
      return 'users'
    case 'downloads':
      return 'download'
    case 'equalizer':
      return 'equalizer'
    case 'keybinds':
      return 'keyboard'
    case 'library':
      return 'music'
    case 'server':
      return 'globe'
  }
}

function tabLabel(name: ProfileTab): string {
  switch (name) {
    case 'account':
      return 'Account'
    case 'downloads':
      return 'Downloads'
    case 'equalizer':
      return 'Equalizer'
    case 'keybinds':
      return 'Keybinds'
    case 'library':
      return 'Library'
    case 'server':
      return 'Server'
  }
}

export function ProfilePage({
  profile,
  loading,
  error,
  notice,
  accessToken,
  onUpdateEmail,
  onChangePassword,
  onUploadAvatar,
  onRemoveAvatar,
  withAccessToken,
  onRefresh,
  onLibraryChanged,
  onGenreLookupStatus,
  onAnalysisStatus,
  onUpdateRunning,
  onLogout,
  onDeleteAccount,
  showKeybinds = false,
  showEqualizer = false,
}: {
  profile: AccountProfile | null
  loading: boolean
  error: string
  notice: string
  accessToken: string
  onUpdateEmail: (email: string) => Promise<boolean>
  onChangePassword: (currentPassword: string, newPassword: string) => Promise<boolean>
  onUploadAvatar: (file: File) => Promise<boolean>
  onRemoveAvatar: () => Promise<boolean>
  withAccessToken: WithAccessToken
  onRefresh?: () => void
  onLibraryChanged?: () => void
  onGenreLookupStatus?: (status: GenreLookupStatus | null) => void
  onAnalysisStatus?: (status: AudioAnalysisStatus | null) => void
  onUpdateRunning?: (running: boolean) => void
  onLogout?: () => void
  onDeleteAccount: () => Promise<boolean>
  /** Desktop shell only: keyboard shortcuts are stored per device. */
  showKeybinds?: boolean
  /** Desktop shell only: the Web Audio equalizer runs in the desktop webview. */
  showEqualizer?: boolean
}) {
  const [email, setEmail] = useState(profile?.email ?? '')
  const [currentPassword, setCurrentPassword] = useState('')
  const [newPassword, setNewPassword] = useState('')
  const [confirmPassword, setConfirmPassword] = useState('')
  const [passwordError, setPasswordError] = useState('')
  const [savingEmail, setSavingEmail] = useState(false)
  const [savingPassword, setSavingPassword] = useState(false)
  const [savingAvatar, setSavingAvatar] = useState(false)
  const [confirmingDelete, setConfirmingDelete] = useState(false)
  const [deletingAccount, setDeletingAccount] = useState(false)
  const [tab, setTab] = useState<ProfileTab>('account')
  // Bumped when the pairing QR creates the reusable invite, so the list below
  // reloads without the admin leaving the page.
  const [invitesVersion, setInvitesVersion] = useState(0)
  const avatarInputRef = useRef<HTMLInputElement>(null)

  const isAdmin = profile?.role === 'admin'
  const showDownloads = offlineDownloadsSupported() || getOfflinePlaylists().length > 0
  const tabs: ProfileTab[] = [
    'account',
    ...(showEqualizer ? (['equalizer'] as const) : []),
    ...(showDownloads ? (['downloads'] as const) : []),
    ...(showKeybinds ? (['keybinds'] as const) : []),
    ...(isAdmin ? (['library', 'server'] as const) : []),
  ]
  // The profile can arrive after the page rendered; never leave the panel on a
  // tab that just disappeared.
  const activeTab = tabs.includes(tab) ? tab : 'account'

  async function submitAvatar(event: ChangeEvent<HTMLInputElement>) {
    const file = event.target.files?.[0]
    event.target.value = ''
    if (!file) return
    setSavingAvatar(true)
    await onUploadAvatar(file)
    setSavingAvatar(false)
  }

  async function removeAvatar() {
    setSavingAvatar(true)
    await onRemoveAvatar()
    setSavingAvatar(false)
  }

  async function submitEmail(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    setSavingEmail(true)
    const updated = await onUpdateEmail(email.trim().toLowerCase())
    if (updated) setEmail(email.trim().toLowerCase())
    setSavingEmail(false)
  }

  async function submitPassword(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    setPasswordError('')
    if (newPassword !== confirmPassword) {
      setPasswordError('The new passwords do not match.')
      return
    }

    setSavingPassword(true)
    const updated = await onChangePassword(currentPassword, newPassword)
    setSavingPassword(false)
    if (updated) {
      setCurrentPassword('')
      setNewPassword('')
      setConfirmPassword('')
    }
  }

  async function deleteConfirmed() {
    setDeletingAccount(true)
    const deleted = await onDeleteAccount()
    setDeletingAccount(false)
    if (!deleted) setConfirmingDelete(false)
  }

  return (
    <section className="profile-page" aria-labelledby="profile-heading">
      <div className="profile-page__head">
        <h1 id="profile-heading">Profile</h1>
      </div>

      <header className="profile-hero">
        {profile ? (
          <button
            className="profile-avatar-trigger"
            type="button"
            disabled={savingAvatar}
            aria-label="Change profile picture"
            onClick={() => avatarInputRef.current?.click()}
          >
            <Avatar
              accessToken={accessToken}
              hasAvatar={profile.hasAvatar}
              name={profile.username}
              size={76}
              userId={profile.userId}
            />
            <span className="profile-avatar-trigger__overlay" aria-hidden="true">
              <Icon name="upload" size={16} />
            </span>
          </button>
        ) : (
          <span className="profile-hero__avatar" aria-hidden="true" />
        )}
        <div className="profile-hero__text">
          {profile ? (
            <>
              <div className="profile-hero__identity">
                <strong className="profile-hero__name">{profile.username}</strong>
                <span className={`profile-role-badge${isAdmin ? ' profile-role-badge--admin' : ''}`}>
                  {isAdmin ? 'Administrator' : 'Member'}
                </span>
              </div>
              <p className="profile-role">
                Signed in as {profile.username} · {isAdmin ? 'Administrator' : 'User'}
              </p>
              {profile.email && <span className="profile-hero__email">{profile.email}</span>}
            </>
          ) : (
            <div className="profile-hero__skeleton" aria-hidden="true" />
          )}
        </div>
        {profile && (
          <div className="profile-avatar-actions">
            <button
              className="dialog-secondary"
              type="button"
              disabled={savingAvatar}
              onClick={() => avatarInputRef.current?.click()}
            >
              {savingAvatar ? 'Saving…' : 'Upload picture'}
            </button>
            {profile.hasAvatar && (
              <button
                className="text-button profile-avatar-remove"
                type="button"
                disabled={savingAvatar}
                onClick={() => void removeAvatar()}
              >
                Remove
              </button>
            )}
            <input
              accept="image/png,image/jpeg,image/webp,image/gif"
              hidden
              onChange={(event) => void submitAvatar(event)}
              ref={avatarInputRef}
              type="file"
            />
          </div>
        )}
      </header>

      {error && <div className="notice notice--error" role="alert">{error}</div>}
      {notice && <div className="notice notice--success" role="status">{notice}</div>}

      {loading && !profile ? (
        <div className="library-state" role="status">Loading your profile…</div>
      ) : profile ? (
        <>
          <div className="profile-tabs-wrap">
            <nav className="profile-tabs" role="tablist" aria-label="Profile sections">
              {tabs.map((id) => (
                <button
                  key={id}
                  className={`profile-tab${activeTab === id ? ' profile-tab--active' : ''}`}
                  type="button"
                  role="tab"
                  id={`profile-tab-${id}`}
                  aria-selected={activeTab === id}
                  aria-controls={`profile-panel-${id}`}
                  onClick={() => setTab(id)}
                >
                  <Icon name={tabIcon(id)} size={15} />
                  <span>{tabLabel(id)}</span>
                </button>
              ))}
            </nav>
          </div>

          <div
            key={activeTab}
            className="profile-panel"
            role="tabpanel"
            id={`profile-panel-${activeTab}`}
            aria-labelledby={`profile-tab-${activeTab}`}
          >
            {profile && activeTab === 'account' && (
              <>
                <TasteProfileCard
                  withAccessToken={withAccessToken}
                  onSaved={() => {
                    onLibraryChanged?.()
                    onRefresh?.()
                  }}
                />

                <div className="profile-grid">
                  <form className="profile-card profile-form" onSubmit={(event) => void submitEmail(event)}>
                    <div className="profile-card__head">
                      <h2>Email address</h2>
                      <p>Stored on this server and not verified.</p>
                    </div>
                    <div className="profile-form__fields">
                      <div className="profile-field">
                        <label htmlFor="profile-username">Username</label>
                        <input id="profile-username" readOnly value={profile.username} />
                      </div>
                      <div className="profile-field">
                        <label htmlFor="profile-email">Email</label>
                        <input
                          autoComplete="email"
                          id="profile-email"
                          maxLength={254}
                          onChange={(event) => setEmail(event.target.value)}
                          required
                          type="email"
                          value={email}
                        />
                      </div>
                    </div>
                    <div className="profile-form__footer">
                      <button
                        className="primary-button"
                        disabled={savingEmail || email.trim().toLowerCase() === (profile.email ?? '')}
                        type="submit"
                      >
                        {savingEmail ? 'Saving…' : 'Save email'}
                      </button>
                    </div>
                  </form>

                  <form className="profile-card profile-form" onSubmit={(event) => void submitPassword(event)}>
                    <div className="profile-card__head">
                      <h2>Change password</h2>
                      <p>Your other signed-in devices will be logged out.</p>
                    </div>
                    <div className="profile-form__fields">
                      <div className="profile-field">
                        <label htmlFor="current-password">Current password</label>
                        <input
                          autoComplete="current-password"
                          id="current-password"
                          onChange={(event) => setCurrentPassword(event.target.value)}
                          required
                          type="password"
                          value={currentPassword}
                        />
                      </div>
                      <div className="profile-field">
                        <label htmlFor="new-password">New password</label>
                        <input
                          autoComplete="new-password"
                          id="new-password"
                          minLength={12}
                          onChange={(event) => setNewPassword(event.target.value)}
                          required
                          type="password"
                          value={newPassword}
                        />
                      </div>
                      <div className="profile-field">
                        <label htmlFor="confirm-password">Confirm new password</label>
                        <input
                          autoComplete="new-password"
                          id="confirm-password"
                          minLength={12}
                          onChange={(event) => setConfirmPassword(event.target.value)}
                          required
                          type="password"
                          value={confirmPassword}
                        />
                      </div>
                    </div>
                    {passwordError && <p className="form-error" role="alert">{passwordError}</p>}
                    <div className="profile-form__footer">
                      <button
                        className="primary-button"
                        disabled={savingPassword || !currentPassword || newPassword.length < 12 || !confirmPassword}
                        type="submit"
                      >
                        {savingPassword ? 'Updating…' : 'Update password'}
                      </button>
                    </div>
                  </form>
                </div>

                <PlaybackSettingsCard />
                <RadioDjSettingsCard withAccessToken={withAccessToken} />
                <ScrobblingCard withAccessToken={withAccessToken} />
                <SessionsCard withAccessToken={withAccessToken} onCurrentRevoked={onLogout} />
                <div className="profile-card profile-form">
                  <div className="profile-card__head">
                    <h2>Delete account</h2>
                    <p>
                      Permanently delete your account, playlists, likes, downloads and
                      listening history from the server. This cannot be undone.
                    </p>
                  </div>
                  <div className="profile-form__footer">
                    {confirmingDelete ? (
                      <>
                        <button
                          className="danger-button"
                          disabled={deletingAccount}
                          type="button"
                          onClick={() => void deleteConfirmed()}
                        >
                          {deletingAccount ? 'Deleting…' : 'Confirm delete account'}
                        </button>
                        <button
                          className="dialog-secondary"
                          disabled={deletingAccount}
                          type="button"
                          onClick={() => setConfirmingDelete(false)}
                        >
                          Cancel
                        </button>
                      </>
                    ) : (
                      <button
                        className="danger-button"
                        type="button"
                        onClick={() => setConfirmingDelete(true)}
                      >
                        Delete account
                      </button>
                    )}
                  </div>
                </div>
              </>
            )}

            {activeTab === 'downloads' && <OfflineDownloadsCard />}

            {profile && activeTab === 'equalizer' && <EqualizerCard />}

            {profile && activeTab === 'keybinds' && <KeybindSettingsCard />}

            {profile && isAdmin && activeTab === 'library' && (
              <>
                <LibraryLocationCard withAccessToken={withAccessToken} />
                <AudioAnalysisCard
                  withAccessToken={withAccessToken}
                  onRefresh={onRefresh}
                  onLibraryChanged={onLibraryChanged}
                  onGenreLookupStatus={onGenreLookupStatus}
                  onAnalysisStatus={onAnalysisStatus}
                />
              </>
            )}

            {profile && isAdmin && activeTab === 'server' && (
              <>
                <ServerUpdateCard
                  withAccessToken={withAccessToken}
                  onUpdateRunning={onUpdateRunning}
                />
                <AdminRadioDjCard withAccessToken={withAccessToken} />
                <ServerSyncCard withAccessToken={withAccessToken} />
                <ConnectDeviceCard
                  withAccessToken={withAccessToken}
                  onCodeCreated={() => setInvitesVersion((version) => version + 1)}
                />
                <InviteManager key={invitesVersion} withAccessToken={withAccessToken} />
                <AccountManagerCard
                  withAccessToken={withAccessToken}
                  currentUserId={profile.userId}
                />
              </>
            )}
          </div>
        </>
      ) : null}
    </section>
  )
}
