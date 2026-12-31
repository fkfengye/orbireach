using System;
using System.Windows.Forms;

namespace RemoteLink {
 internal sealed class PairingConsentDialog:Form {
  readonly Func<DateTimeOffset> clock;
  readonly ApprovalDeadline deadline;
  readonly PairingConsentView view;
  readonly Timer timer=new Timer(){Interval=250};

  public string ProposalId{get;private set;}
  public bool Approved{get;private set;}

  public PairingConsentDialog(string proposalId,string localFingerprint,string peerFingerprint,
   DateTimeOffset expires,Func<DateTimeOffset> clock=null){
   string code=PairingVerificationCode.Create(proposalId,localFingerprint,peerFingerprint);
   ProposalId=proposalId;
   this.clock=clock??(()=>DateTimeOffset.UtcNow);
   deadline=new ApprovalDeadline(expires);
   SuspendLayout();
   view=new PairingConsentView(this,code,()=>ShowDetails(localFingerprint,peerFingerprint));
   BindEvents();
   ResumeLayout(true);
   UpdateState();
  }

  void ShowDetails(string local,string peer){
   view.ShowDetails(local,peer);
  }

  void BindEvents(){
   view.Confirmed.CheckedChanged+=(sender,args)=>UpdateState();
   timer.Tick+=(sender,args)=>UpdateState();
   view.Approve.Click+=(sender,args)=>Approve();
   view.Reject.Click+=(sender,args)=>Reject();
   FormClosing+=(sender,args)=>OnApprovalClosing();
   Shown+=(sender,args)=>{
    view.Reject.Focus();
    UpdateState();
    timer.Start();
   };
  }

  void UpdateState(){
   view.Render(deadline.Observe(clock()));
  }

  void Approve(){
   var remaining=deadline.Observe(clock());
   view.Render(remaining);
   if(!view.Confirmed.Checked||remaining<=TimeSpan.Zero)return;
   Approved=true;
   DialogResult=DialogResult.OK;
   Close();
  }

  void Reject(){
   Approved=false;
   DialogResult=DialogResult.Cancel;
   Close();
  }

  void OnApprovalClosing(){
   if(!Approved||!view.Confirmed.Checked||deadline.Observe(clock())<=TimeSpan.Zero){
    Approved=false;
    DialogResult=DialogResult.Cancel;
   }
   timer.Stop();
  }

  protected override void Dispose(bool disposing){
   if(disposing)timer.Dispose();
   base.Dispose(disposing);
  }
 }
}
