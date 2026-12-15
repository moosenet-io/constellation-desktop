// Ordered PC integration composition boundary. Constructed only by the existing host with Core-owned adapters.
using System;using System.Collections.Generic;
using MooseNet.Meridian.Lens;using MooseNet.Meridian.Cockpit;
using MooseNet.Meridian.Traffic;using MooseNet.Meridian.Traffic.Network;
namespace MooseNet.Meridian.FlightIntegration {
 public sealed partial class FlightModules {
  readonly Func<string,bool> flag;
  public FlightModules(Func<string,bool> featureFlag=null){flag=featureFlag??delegate{return false;};}
  public bool Enabled(string key){try{return flag(key);}catch{return false;}}
  sealed class Camera:ICameraPort {
   readonly FlightModules owner;readonly ICameraPort port;
   public Camera(FlightModules owner,ICameraPort port){this.owner=owner;this.port=port;}
   public bool LoadCustomSlot(int slot){return owner.Enabled("meridian.lens.pc")&&port.LoadCustomSlot(slot);}
   public bool Select(int state,int type,int index){return owner.Enabled("meridian.lens.pc")&&port.Select(state,type,index);}
  }
  public Director Lens(Calibration calibration,ICameraPort camera,IShotBus coreShots){
   if(!Enabled("meridian.lens.pc"))return null;
   if(calibration==null||camera==null||coreShots==null)throw new ArgumentNullException("Core camera adapters");
   return new Director(calibration,new Camera(this,camera),coreShots); // default Live is observation-only
  }
  public SipRegistration Sip(SipMapper mapper,ISipSession session,IDisplayPort display=null,
   IHidPort hid=null,SipOutput output=null,bool displayProven=false,bool hidProven=false){
   if(!Enabled("meridian.cockpit.sip.pc"))return null;
   if(mapper==null||session==null)throw new ArgumentNullException("Core SIP adapters");
   return new SipRegistration(this,new SipHost(mapper,session,display,hid,output),displayProven,hidProven);
  }
  public sealed class SipRegistration {
   readonly FlightModules owner;readonly SipHost host;readonly bool displayProven,hidProven;
   internal SipRegistration(FlightModules owner,SipHost host,bool displayProven,bool hidProven){this.owner=owner;this.host=host;this.displayProven=displayProven;this.hidProven=hidProven;}
   public void Tick(long now){bool on=owner.Enabled("meridian.cockpit.sip.pc");
    host.Tick(now,on,displayProven&&owner.Enabled("meridian.cockpit.sip.display"),hidProven&&owner.Enabled("meridian.cockpit.sip.hid"));}
  }
  sealed class WorldSim:IWorldSim {
   readonly FlightModules owner;readonly IWorldSim sim;
   public WorldSim(FlightModules owner,IWorldSim sim){this.owner=owner;this.sim=sim;}
   void Require(){if(!owner.Enabled("meridian.traffic.world.pc"))throw new InvalidOperationException("World effects disabled");}
   public void CreateAircraft(uint r,string title,string tail,Pose p,uint speed){Require();sim.CreateAircraft(r,title,tail,p,speed);}
   public void CreateProp(uint r,string title,Pose p){Require();sim.CreateProp(r,title,p);}
   public void Route(uint id,IList<RoutePoint> route){Require();sim.Route(id,route);}
   public void Systems(uint id,Systems d,Systems previous,bool lights,bool engines){Require();sim.Systems(id,d,previous,lights,engines);}
   public void Position(uint id,Pose p){Require();sim.Position(id,p);}
   public void JetwayProbe(uint id,string airport,int parking){Require();sim.JetwayProbe(id,airport,parking);}
   // WorldTrafficPort supplies ONLY correlated owned IDs; revocation must permit safe cleanup.
   public void Remove(uint id,uint request){sim.Remove(id,request);}
  }
  public WorldTrafficPort World(ulong generation,IWorldSim sdk,Capabilities proven,IEnumerable<string> installedAircraft,
   IEnumerable<string> installedProps,int paceObjectBudget,IWorldJournal durableIntent){
   if(!Enabled("meridian.traffic.world.pc"))return null;
   if(sdk==null||proven==null||durableIntent==null)throw new ArgumentNullException("Traffic authority/intent adapters");
   // Apply Core-ordered NetworkPermission before entering VATSIM mode. It expires and binds movement/object IDs.
   return new WorldTrafficPort(generation,new WorldSim(this,sdk),proven,installedAircraft,installedProps,paceObjectBudget,durableIntent);
  }
  sealed class Transient:ICoreTransientTraffic {
   readonly FlightModules owner;readonly ICoreTransientTraffic core;
   public Transient(FlightModules owner,ICoreTransientTraffic core){this.owner=owner;this.core=core;}
   public bool Available{get{return owner.Enabled("meridian.traffic.network.pc")&&core.Available;}}
   public bool TryLocalTransient(string session,string type,object data){return Available&&core.TryLocalTransient(session,type,data);}
  }
  public SessionTrafficPort Network(ICoreTransientTraffic core){
   if(!Enabled("meridian.traffic.network.pc"))return null;
   if(core==null)throw new ArgumentNullException("Core transient traffic adapter");
   return new SessionTrafficPort(new Transient(this,core));
  }
 }
}
